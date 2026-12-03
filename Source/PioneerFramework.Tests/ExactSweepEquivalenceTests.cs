using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework.Combat;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

/// <summary>
/// **预排序单轴扫描（ExactSweep）的等价性闸门**（2026-11-29 性能批）。
///
/// 引擎里 `CollectLocalContacts` 有两条路：无相对旋转时走"预排序单轴扫描"，否则走旧 clip+小树。
/// 本测试在同一批场景上**开/关** `ExactSweepEnabled`，要求逐步位置/速度一致——
/// 即"换候选枚举方式"不许改变物理结果。
///
/// 另外钉住：多 part 船（8 件 / 256 件）也必须走到扫描路径（计数器 &gt; 0），
/// 否则等价性测试测的是旧路径自己。
/// </summary>
public class ExactSweepEquivalenceTests
{
    private sealed class Sample { public double AX, BX, AVX, BVX, AY, BY; }

    private static List<SpacePart> Grid(int nx, int ny, int nz, double size)
    {
        var parts = new List<SpacePart>(nx * ny * nz);
        int id = 1;
        for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    parts.Add(new SpacePart
                    {
                        partId = id++,
                        positionShip = new DVector3(x * size, y * size, z * size),
                        boundsSizeShip = new DVector3(size, size, size),
                    });
        return parts;
    }

    private static SpaceEntityGroup Ship(SpaceAiRuntimeTestHost host, double x, double y, List<SpacePart> parts)
    {
        int gid = host.Space.AllocGroupId();
        int eid = host.Space.AllocEntityId();
        var group = new SpaceEntityGroup(gid, 2)
        {
            IsMovable = true, IsCollidable = true, CelestialBodyId = 0, exemptPlanetCollision = true,
        };
        group.CurrentOrbit = new OrbitState
        {
            positionSystem = (SystemVec3)new DVector3(x, y, 0),
            velocitySystem = (SystemVec3)DVector3.zero,
            rotation = DQuaternion.identity,
        };
        host.Space.RegisterGroup(group);
        var entity = new SpaceEntity(eid, 2)
        {
            GroupId = gid, IsCollidable = true, IsMovable = true,
            IsAffectedByGravity = false, HasMap = false, CanInteract = false,
        };
        entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
        entity.SetParts(parts);
        host.Space.RegisterEntity(entity);
        group.AddEntity(eid);
        return group;
    }

    private static void TinyGravity(SpaceAiRuntimeTestHost host)
    {
        var bodies = host.Game.GetComponent<CelestialBodyManager>();
        var table = (Dictionary<int, CelestialBodyInfo>)AccessTools.Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
        table[0] = table[0] with { gravitationalParameter = 1e-100 };
    }

    /// <summary>两艘 n 件船，B 以 0.5 m/s 顶上去，跑 steps 步。</summary>
    private static List<Sample> Simulate(int n, double width, bool sweep, int steps, out int sweepUses)
    {
        var samples = new List<Sample>();
        bool prev = CombatManager.ExactSweepEnabled;
        CombatManager.ExactSweepEnabled = sweep;
        int uses = 0;
        try
        {
            TimeScaleProtocolTests.WithClock((host, clock) =>
            {
                TinyGravity(host);
                const double y = -2e8;
                var partsA = Grid(n, n, n, 2.0);
                var partsB = Grid(n, n, n, 2.0);
                var a = Ship(host, 1e9 + 19900.0, y, partsA);
                var b = Ship(host, 1e9 + 19900.0 + width, y, partsB);
                CombatManager.ResetExactSweepCounters();
                for (int i = 1; i <= steps; i++)
                {
                    b.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-0.5, 0, 0);
                    TimeScaleProtocolTests.SetTick(100 + i);
                    host.Space.AdvancePhysics(100 + i);
                    samples.Add(new Sample
                    {
                        AX = a.CurrentOrbit.positionSystem.v.x,
                        AY = a.CurrentOrbit.positionSystem.v.y,
                        BX = b.CurrentOrbit.positionSystem.v.x,
                        BY = b.CurrentOrbit.positionSystem.v.y,
                        AVX = a.CurrentOrbit.velocitySystem.v.x,
                        BVX = b.CurrentOrbit.velocitySystem.v.x,
                    });
                }
                uses = CombatManager.ExactSweepUses;
            }, 100);
        }
        finally
        {
            CombatManager.ExactSweepEnabled = prev;
        }
        sweepUses = uses;
        return samples;
    }

    [Theory]
    [InlineData(2, 3.5)]    // 8 件，轻挤压
    [InlineData(2, 2.0)]    // 8 件，深挤压
    [InlineData(4, 7.0)]    // 64 件
    [InlineData(6, 11.5)]   // 216 件（贴近 256 件的深树）
    public void SweepMatchesLegacyPath(int n, double width)
    {
        var legacy = Simulate(n, width, sweep: false, steps: 12, out _);
        var sweep = Simulate(n, width, sweep: true, steps: 12, out int uses);
        Assert.True(uses > 0, "扫描路径一次都没走到（等价性测试测的是旧路径自己）");
        Assert.Equal(legacy.Count, sweep.Count);
        for (int i = 0; i < legacy.Count; i++)
        {
            Assert.True(Math.Abs(legacy[i].AX - sweep[i].AX) < 1e-9, $"步{i + 1} A.x 不一致");
            Assert.True(Math.Abs(legacy[i].BX - sweep[i].BX) < 1e-9, $"步{i + 1} B.x 不一致");
            Assert.True(Math.Abs(legacy[i].AY - sweep[i].AY) < 1e-9, $"步{i + 1} A.y 不一致");
            Assert.True(Math.Abs(legacy[i].BY - sweep[i].BY) < 1e-9, $"步{i + 1} B.y 不一致");
            Assert.True(Math.Abs(legacy[i].AVX - sweep[i].AVX) < 1e-9, $"步{i + 1} A.vx 不一致");
            Assert.True(Math.Abs(legacy[i].BVX - sweep[i].BVX) < 1e-9, $"步{i + 1} B.vx 不一致");
        }
    }

    /// <summary>相对旋转非零时必须退回旧路径（否则 x 序失效会漏检）。</summary>
    [Fact]
    public void RotatedPairFallsBackToLegacyPath()
    {
        TimeScaleProtocolTests.WithClock((host, clock) =>
        {
            TinyGravity(host);
            const double y = -2e8;
            var a = Ship(host, 1e9 + 19900.0, y, Grid(2, 2, 2, 2.0));
            var b = Ship(host, 1e9 + 19900.0 + 3.5, y, Grid(2, 2, 2, 2.0));
            b.CurrentOrbit.rotation = DQuaternion.AngleAxis(0.2, new DVector3(0, 0, 1));
            b.OrbitDirty = true;
            CombatManager.ResetExactSweepCounters();
            for (int i = 1; i <= 6; i++)
            {
                TimeScaleProtocolTests.SetTick(100 + i);
                host.Space.AdvancePhysics(100 + i);
            }
            Assert.Equal(0, CombatManager.ExactSweepUses);
        }, 100);
    }
}
