using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using PioneerFramework.Combat;
using Verse;
using Xunit;

namespace PioneerFramework.Tests;

/// <summary>
/// **贴靠静置抖动**（2026-11-29，交接件《碰撞与持久接触》§4）。
///
/// 场景：两艘 **40×560×40 单件船**（长轴 Y），零相对速度、关引力、`DebugDetailedCollision=false`；
/// 先跑 2 个物理步让出生相位过去（同时让首个接触瞬态结算完），再静止采样 20 步。
/// 走的是生产链：`SpaceGameComp.AdvancePhysics` → `CombatManager.OnPhysicsStepCompleted`
/// → `SyncAllShipsToGrid` → `CheckShipCollisions`（精确 part 窄相 + `ResolveContacts`）。
///
/// 记录（逐步）：A/B 组位置、相对间距、**生产同一个窄相函数**重建的最深穿透与法线符号。
/// 判据（§4）：
///   · `max|Δpos| &lt; 0.05 m` 且穿透不增长 ⇒ PASS；
///   · 间距正负交替 / 单步 &gt; 0.1 m / 法线翻转 ⇒ FAIL（抖动实锤）。
///
/// ⚠ 与交接件 §4 的两处口径差异（写死在这里，不靠注释口口相传）：
///   1. §4 原坐标 `x=1e9+19900 / 1e9+20050` 两船相距 150 m、船宽只有 40 m ⇒ **其实不接触**；
///      这里按「间距 = halfA+halfB+gap」摆放，gap 取 0 / −2 / −20（贴面 / 轻挤压 / 深挤压）。
///   2. §4 的「等 2 步 AddShip」在本树里同时把首个接触瞬态结算掉（出生后第一个物理步就会响应），
///      所以挤压场景的**瞬态**单独断言（2 步内把穿透结算到 ≤1 mm），20 步窗口只量稳态。
/// </summary>
public class RestingContactTests
{
    private const double HalfX = 20.0;      // 40 宽
    private const double HalfY = 280.0;     // 560 长
    private const double HalfZ = 20.0;
    private const double RestDistance = 2 * HalfX;
    private const int WarmupSteps = 2;
    private const int SampleSteps = 20;

    private sealed class Rig
    {
        public SpaceEntityGroup Group;
        public double X => Group.CurrentOrbit.positionSystem.v.x;
    }

    private static Rig Ship(SpaceAiRuntimeTestHost host, double x, double y)
    {
        int gid = host.Space.AllocGroupId();
        int eid = host.Space.AllocEntityId();
        var group = new SpaceEntityGroup(gid, 2)
        {
            IsMovable = true,
            IsCollidable = true,
            CelestialBodyId = 0,
            exemptPlanetCollision = true,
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
            GroupId = gid,
            IsCollidable = true,
            IsMovable = true,
            IsAffectedByGravity = false,   // §4：关引力，隔离求解器本身
            HasMap = false,
            CanInteract = false,
        };
        entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
        entity.SetParts(new List<SpacePart>
        {
            new SpacePart { partId = 1, positionShip = DVector3.zero, boundsSizeShip = new DVector3(2 * HalfX, 2 * HalfY, 2 * HalfZ) },
        });
        host.Space.RegisterEntity(entity);
        group.AddEntity(eid);
        return new Rig { Group = group };
    }

    private static void TinyGravity(SpaceAiRuntimeTestHost host)
    {
        var bodies = host.Game.GetComponent<CelestialBodyManager>();
        var table = (Dictionary<int, CelestialBodyInfo>)AccessTools.Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
        table[0] = table[0] with { gravitationalParameter = 1e-100 };
    }

    /// <summary>生产同一个窄相函数（只读）重建流形：返回最深穿透与法线 x 符号（A→B，+1 = 指向 B）。</summary>
    private static (int count, double deepest, int normalSign) Manifold(double ax, double bx)
    {
        var half = new DVector3(HalfX, HalfY, HalfZ);
        var parts = new List<CombatManager.PartLocal>
        {
            new(DVector3.zero, half, half, DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
        };
        var other = new List<CombatManager.PartLocal> { parts[0] };
        var contacts = new List<CollisionContactPoint>();
        CombatManager.CollectLocalExactForTest(parts, other, DQuaternion.identity,
            new DVector3(bx - ax, 0, 0), DVector3.zero, DQuaternion.identity, contacts);
        if (contacts.Count == 0) return (0, 0.0, 0);
        int best = 0;
        for (int i = 1; i < contacts.Count; i++)
            if (contacts[i].Penetration > contacts[best].Penetration) best = i;
        return (contacts.Count, contacts[best].Penetration, Math.Sign(Math.Round(contacts[best].Normal.x, 3)));
    }

    private sealed class Readings
    {
        public double MaxDeltaA, MaxDeltaB, MaxResidual, MinGap = double.MaxValue, MaxGap = double.MinValue;
        /// <summary>相对位移（判据用）：|Δ(B−A)| 的最大值。绝对位移里的共同项不算抖动。</summary>
        public double MaxRelDelta;
        public int GapFlips, NormalFlips;
        public double MaxDelta => Math.Max(MaxDeltaA, MaxDeltaB);
    }

    /// <summary>跑一个场景并返回稳态读数（瞬态 = 前 2 步）。</summary>
    /// <param name="commonVelocityX">整对船的**共同**速度（模拟"换系后被帧带走"，用来钉死判据口径）。</param>
    private static Readings Run(double gap0, double pushMetersPerSecond, double commonVelocityX,
        out double gapAfterWarmup, out int warmupContacts, out double initialPenetration)
    {
        Readings r = null;
        double afterGap = 0;
        int contactsDuringWarmup = 0;
        double initialPen = 0;
        TimeScaleProtocolTests.WithClock((host, clock) =>
        {
            TinyGravity(host);
            const double baseX = 1e9 + 19900.0;
            const double y = -2e8;
            var a = Ship(host, baseX, y);
            var b = Ship(host, baseX + RestDistance + gap0, y);
            if (commonVelocityX != 0.0)
            {
                var v = (SystemVec3)new DVector3(commonVelocityX, 0, 0);
                a.Group.CurrentOrbit.velocitySystem = v;
                b.Group.CurrentOrbit.velocitySystem = v;
                a.Group.OrbitDirty = true;
                b.Group.OrbitDirty = true;
            }

            // 瞬态量在**跑物理步之前**取：一跑就被响应结算掉了，量"结算后"只会看到 0。
            var (initialCount, initialResidual, _) = Manifold(a.X, b.X);
            contactsDuringWarmup = initialCount;
            initialPen = initialResidual;

            for (int i = 1; i <= WarmupSteps; i++)
            {
                TimeScaleProtocolTests.SetTick(100 + i);
                host.Space.AdvancePhysics(100 + i);
            }
            afterGap = b.X - a.X - RestDistance;

            var readings = new Readings();
            double pa = a.X, pb = b.X;
            double relPrev = pb - pa;
            int lastGapSign = 0, lastNormalSign = 0;
            for (int step = 1; step <= SampleSteps; step++)
            {
                if (pushMetersPerSecond > 0)
                    b.Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-pushMetersPerSecond, 0, 0);
                TimeScaleProtocolTests.SetTick(102 + step);
                host.Space.AdvancePhysics(102 + step);

                double na = a.X, nb = b.X;
                double da = na - pa, db = nb - pb;
                double rel = nb - na;
                double gap = rel - RestDistance;
                var (_, residual, normalSign) = Manifold(na, nb);
                readings.MaxRelDelta = Math.Max(readings.MaxRelDelta, Math.Abs(rel - relPrev));
                readings.MaxDeltaA = Math.Max(readings.MaxDeltaA, Math.Abs(da));
                readings.MaxDeltaB = Math.Max(readings.MaxDeltaB, Math.Abs(db));
                readings.MaxResidual = Math.Max(readings.MaxResidual, residual);
                readings.MinGap = Math.Min(readings.MinGap, gap);
                readings.MaxGap = Math.Max(readings.MaxGap, gap);
                int gs = Math.Sign(Math.Round(gap, 6));
                if (gs != 0)
                {
                    if (lastGapSign != 0 && gs != lastGapSign) readings.GapFlips++;
                    lastGapSign = gs;
                }
                if (normalSign != 0)
                {
                    if (lastNormalSign != 0 && normalSign != lastNormalSign) readings.NormalFlips++;
                    lastNormalSign = normalSign;
                }
                pa = na;
                pb = nb;
                relPrev = rel;
            }
            r = readings;
        }, 100);
        gapAfterWarmup = afterGap;
        warmupContacts = contactsDuringWarmup;
        initialPenetration = initialPen;
        return r;
    }

    private static string Describe(string name, Readings r, double gapAfterWarmup) =>
        $"{name}: 瞬态后间距={gapAfterWarmup:F4}m｜max|Δ相对|={r.MaxRelDelta:F4}m｜max|Δ绝对| A={r.MaxDeltaA:F4} B={r.MaxDeltaB:F4}｜" +
        $"最大残余穿透={r.MaxResidual:F5}m｜间距区间=[{r.MinGap:F4},{r.MaxGap:F4}]m｜翻向 间距={r.GapFlips} 法线={r.NormalFlips}";

    private static void AssertNoJitter(string name, Readings r, double gapAfterWarmup)
    {
        string d = Describe(name, r, gapAfterWarmup);
        Assert.True(r.MaxRelDelta < 0.05, "max|Δ相对| 超 PASS 门限（>0.05m）：" + d);
        Assert.True(r.MaxResidual <= 0.005, "残余穿透在增长/未结算（>5mm）：" + d);
        Assert.Equal(0, r.GapFlips);
        Assert.Equal(0, r.NormalFlips);
    }

    [Fact]
    public void TouchingShips_HoldPosition_NoJitter()
    {
        var r = Run(0.0, 0.0, 0.0, out double gap, out int warmupContacts, out double initialPen);
        AssertNoJitter("贴面 gap=0", r, gap);
        Assert.Equal(0, warmupContacts);          // 贴面本来就不接触：探针不得凭空造出接触
        Assert.Equal(0.0, r.MaxDelta, 12);
    }

    [Fact]
    public void Squeezed2m_ResolvesInTransient_ThenQuiet()
    {
        var r = Run(-2.0, 0.0, 0.0, out double gap, out int warmupContacts, out double initialPen);
        Assert.True(warmupContacts > 0, "轻挤压 2m 在出生瞬态里应当有接触流形");
        Assert.Equal(2.0, initialPen, 3);          // 瞬态起点确实是 2m 挤压
        Assert.Equal(0.0, gap, 3);                // 2 步内结算到贴面（≤1mm）
        AssertNoJitter("轻挤压 2m", r, gap);
    }

    [Fact]
    public void Squeezed20m_ResolvesInTransient_ThenQuiet()
    {
        var r = Run(-20.0, 0.0, 0.0, out double gap, out int warmupContacts, out double initialPen);
        Assert.True(warmupContacts > 0, "深挤压 20m 在出生瞬态里应当有接触流形");
        Assert.Equal(20.0, initialPen, 3);
        Assert.Equal(0.0, gap, 3);
        AssertNoJitter("深挤压 20m", r, gap);
    }

    /// <summary>
    /// 低速**持续**挤压（每步注入 0.5 m/s ≈ 生产里"轨道/重力每步给相对速度"的等价物）：
    /// 接触帧每步都在，量的是"贴着推"的稳态，而不是一次瞬态。
    /// </summary>
    [Fact]
    public void SustainedLowSpeedPush_KeepsContactWithoutJitter()
    {
        var r = Run(0.0, 0.5, 0.0, out double gap, out _, out _);
        string d = Describe("持续挤 0.5m/s", r, gap);
        Assert.True(r.MaxResidual <= 0.005, "持续挤压下残余穿透 >5mm：" + d);
        Assert.True(r.MinGap >= -0.005, "持续挤压下被推进去超过 5mm：" + d);
        Assert.True(r.MaxGap <= 0.005, "持续挤压下间距被推离超过 5mm（推多了）：" + d);
        Assert.Equal(0, r.GapFlips);
        Assert.Equal(0, r.NormalFlips);
    }

    /// <summary>
    /// 判据口径回归（2026-11-29 游戏日志实证）：整对船被帧带走时（日志里 `[换系]` 后带 34.9 km/s），
    /// 绝对位移可达几十米/步，但接触状态没变。判据必须看**相对**位移，
    /// 否则就会像那次一样把"共同位移"误报成 FAIL（A/B 各 −185.1057 m、间距恒 40.000000 m）。
    /// </summary>
    [Fact]
    public void CommonFrameVelocity_IsNotJitter()
    {
        var r = Run(0.0, 0.0, 1_000.0, out double gap, out _, out _);
        string d = Describe("共同速度 1000 m/s", r, gap);
        Assert.True(r.MaxDelta > 100.0, "共同速度没体现到绝对位移上（探针失效，判据回归没意义）：" + d);
        Assert.True(r.MaxRelDelta < 1e-9, "共同位移被算成相对位移（判据口径又错了）：" + d);
        Assert.True(r.MaxResidual <= 1e-9, "共同位移下不该有接触：" + d);
        Assert.Equal(0, r.GapFlips);
        Assert.Equal(0, r.NormalFlips);
    }
}
