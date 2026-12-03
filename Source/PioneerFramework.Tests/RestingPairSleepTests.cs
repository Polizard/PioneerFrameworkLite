using System;
using System.Collections.Generic;
using HarmonyLib;
using PioneerFramework.Combat;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

/// <summary>
/// **贴靠静置对休眠**（2026-11-29，性能批）的物理正确性闸门。
///
/// 机制：一对船"贴着且几乎不动"时，用一份对级凭证跳过 AABB/隧道/窄相（实测 4–5 µs/步 → ~0.15 µs）。
/// 四道闸门（形状戳 / 相对位移 ≤5cm / 相对速度 ≤2m/s / 相对姿态 ≤0.9°）任何一条不过就退回正常路径。
///
/// 这里钉三件事：
/// ① **等价性**：开/关休眠跑同一场景，位置必须逐位一致（休眠不得改变物理结果）；
/// ② **会休眠**：贴面静置场景确实进了休眠（不是"没生效所以没差别"）；
/// ③ **会唤醒**：休眠后给一个冲量（5 m/s 撞过去），必须重新接触并被推开（不漏接触）。
/// </summary>
public class RestingPairSleepTests
{
    private const double HalfX = 20.0, HalfY = 280.0, HalfZ = 20.0;
    private const double RestDistance = 2 * HalfX;

    private sealed class Sample
    {
        public double AX, BX, AVX, BVX;
    }

    private static SpaceEntityGroup Ship(SpaceAiRuntimeTestHost host, double x, double y)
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
        entity.SetParts(new List<SpacePart>
        {
            new SpacePart { partId = 1, positionShip = DVector3.zero, boundsSizeShip = new DVector3(2 * HalfX, 2 * HalfY, 2 * HalfZ) },
        });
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

    /// <summary>跑一个场景，返回逐步采样（步数含前 2 步出生相位）。</summary>
    private static List<Sample> Simulate(double gap0, bool sleepEnabled, int steps,
        double impulseAtStep = -1, double impulseVelocity = 0.0)
    {
        var samples = new List<Sample>();
        bool previous = CombatManager.RestingPairSleepEnabled;
        CombatManager.RestingPairSleepEnabled = sleepEnabled;
        try
        {
            TimeScaleProtocolTests.WithClock((host, clock) =>
            {
                TinyGravity(host);
                const double y = -2e8;
                var a = Ship(host, 1e9 + 19900.0, y);
                var b = Ship(host, 1e9 + 19900.0 + RestDistance + gap0, y);
                for (int i = 1; i <= steps; i++)
                {
                    if (impulseAtStep == i && impulseVelocity != 0.0)
                        b.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-impulseVelocity, 0, 0);
                    TimeScaleProtocolTests.SetTick(100 + i);
                    host.Space.AdvancePhysics(100 + i);
                    samples.Add(new Sample
                    {
                        AX = a.CurrentOrbit.positionSystem.v.x,
                        BX = b.CurrentOrbit.positionSystem.v.x,
                        AVX = a.CurrentOrbit.velocitySystem.v.x,
                        BVX = b.CurrentOrbit.velocitySystem.v.x,
                    });
                }
            }, 100);
        }
        finally
        {
            CombatManager.RestingPairSleepEnabled = previous;
        }
        return samples;
    }

    [Theory]
    [InlineData(0.0)]    // 贴面静置（会休眠）
    [InlineData(-2.0)]   // 轻挤压（结算后转入静置）
    [InlineData(-20.0)]  // 深挤压
    public void SleepDoesNotChangePhysics(double gap0)
    {
        var awake = Simulate(gap0, sleepEnabled: false, steps: 30);
        var asleep = Simulate(gap0, sleepEnabled: true, steps: 30);
        Assert.Equal(awake.Count, asleep.Count);
        for (int i = 0; i < awake.Count; i++)
        {
            Assert.True(Math.Abs(awake[i].AX - asleep[i].AX) < 1e-9,
                $"步{i + 1} A 位置不一致：{awake[i].AX:F9} vs {asleep[i].AX:F9}（gap0={gap0}）");
            Assert.True(Math.Abs(awake[i].BX - asleep[i].BX) < 1e-9,
                $"步{i + 1} B 位置不一致：{awake[i].BX:F9} vs {asleep[i].BX:F9}（gap0={gap0}）");
            Assert.True(Math.Abs(awake[i].AVX - asleep[i].AVX) < 1e-9, $"步{i + 1} A 速度不一致");
            Assert.True(Math.Abs(awake[i].BVX - asleep[i].BVX) < 1e-9, $"步{i + 1} B 速度不一致");
        }
    }

    [Fact]
    public void RestingPairActuallySleeps()
    {
        CombatManager.ResetRestingPairCounters();
        Simulate(0.0, sleepEnabled: true, steps: 30);
        Assert.True(CombatManager.RestingPairSleeps > 0,
            "贴面静置 30 步一次都没休眠（机制没生效，等价性测试就没有意义）");
    }

    [Fact]
    public void SleepingPairWakesOnImpulseAndStillCollides()
    {
        // 前 10 步静置（应休眠），第 11 步给 B 一个 5 m/s 的撞击速度。
        CombatManager.ResetRestingPairCounters();
        var samples = Simulate(0.0, sleepEnabled: true, steps: 20, impulseAtStep: 11, impulseVelocity: 5.0);
        Assert.True(CombatManager.RestingPairSleeps > 0, "撞击前应当先进入过休眠（否则这条测的不是唤醒）");

        double tipGap = double.MaxValue;
        for (int i = 10; i < samples.Count; i++)
            tipGap = Math.Min(tipGap, samples[i].BX - samples[i].AX - RestDistance);

        // ① 不许穿过去：全程最大穿透 ≤5cm（漏掉撞击会直接穿成负几十米）。
        Assert.True(tipGap > -0.05, $"撞击被漏掉了：最大穿透 {-tipGap:F3} m（>5cm 说明休眠没唤醒）");
        // ② 撞击必须真的发生：等质量、e=0.2 的正撞 ⇒ B 从 −5 m/s 减速、A 被推走（动量传递）。
        Assert.True(Math.Abs(samples[^1].BVX) < 4.0, $"B 速度没被吃掉（等于没撞）：{samples[^1].BVX:F3} m/s");
        Assert.True(samples[^1].AVX < -0.5, $"A 没被推动（动量没传递）：{samples[^1].AVX:F3} m/s");
        // ③ 恢复系数 e≈0.2 ⇒ 撞后分离率 > 0，两船会分开（不该被"粘住"）。
        Assert.True(samples[^1].BX - samples[^1].AX > samples[10].BX - samples[10].AX,
            "撞击后没有分开（被粘住了）");
    }
}
