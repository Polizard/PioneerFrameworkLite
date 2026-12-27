using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using PioneerFramework;
using PioneerFramework.Combat;
using PioneerFramework.Components;
using Verse;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **R1：零响应步占比 + 碰撞链差分**（2026-12-11，探索轨）。
    ///
    /// 事件驱动调度的前提：大多数物理步“没有碰撞事件”。本台架：
    ///   1. 稀疏 64 船 / 50 km / 300 步、密集 32 船 4×4×2 / 30 步，统计**零响应步**；
    ///   2. 差分：同一场景 `IsCollidable=true` vs `false` 的整步差 = **碰撞链（含同步/宽相）上界**。
    ///
    /// 口径：差分含 `SyncAllShipsToGrid` 等，不是纯宽相；零响应 ≠ 零宽相扫描。
    /// </summary>
    public class R1ZeroEventBench
    {
        private readonly ITestOutputHelper _out;
        public R1ZeroEventBench(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;
        private const double Pitch = 2 * Half - 0.002;

        private sealed class Rig
        {
            public SpaceEntityGroup Group = null!;
        }

        private static Rig Ship(SpaceAiRuntimeTestHost host, DVector3 pos, bool collidable)
        {
            int gid = host.Space.AllocGroupId();
            int eid = host.Space.AllocEntityId();
            var group = new SpaceEntityGroup(gid, 2)
            {
                IsMovable = true,
                IsCollidable = collidable,
                CelestialBodyId = 0,
                exemptPlanetCollision = true,
            };
            group.CurrentOrbit = new OrbitState
            {
                positionSystem = (SystemVec3)pos,
                velocitySystem = (SystemVec3)DVector3.zero,
                rotation = DQuaternion.identity,
            };
            host.Space.RegisterGroup(group);

            var entity = new SpaceEntity(eid, 2)
            {
                GroupId = gid,
                IsCollidable = collidable,
                IsMovable = true,
                IsAffectedByGravity = false,
                HasMap = false,
                CanInteract = false,
            };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            var part = new SpacePart
            {
                partId = 1,
                positionShip = DVector3.zero,
                boundsSizeShip = new DVector3(2 * Half, 2 * Half, 2 * Half),
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);
            group.AddEntity(eid);
            return new Rig { Group = group };
        }

        private static void TinyGravity(SpaceAiRuntimeTestHost host)
        {
            var bodies = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools
                .Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
            table[0] = table[0] with { gravitationalParameter = 1e-100 };
        }

        private static int Responses()
            => CombatManager.RespImpact + CombatManager.RespExplosion
             + CombatManager.RespContacts + CombatManager.RespSeparating
             + CombatManager.RespImpactCcd + CombatManager.RespExplosionCcd;

        private readonly struct Stats
        {
            public readonly int Zero, Total, Events;
            public readonly double AvgMs;
            public Stats(int zero, int total, int events, double avgMs)
            {
                Zero = zero; Total = total; Events = events; AvgMs = avgMs;
            }
        }

        private static Stats Run(bool sparse, int startTick, bool collidable)
        {
            int zero = 0, total = 0, events = 0;
            double ms = 0;
            TimeScaleProtocolTests.WithClock((host, _) =>
            {
                TinyGravity(host);
                const double baseX = 1e9 + 19900.0;
                const double baseY = -2e8;

                if (sparse)
                {
                    for (int i = 0; i < 64; i++)
                        Ship(host, new DVector3(baseX + i * 50_000.0, baseY + (i % 8) * 50_000.0, 0), collidable);
                }
                else
                {
                    for (int k = 0; k < 2; k++)
                        for (int j = 0; j < 4; j++)
                            for (int i = 0; i < 4; i++)
                                Ship(host, new DVector3(baseX + i * Pitch, baseY + j * Pitch, k * Pitch), collidable);
                }

                int steps = sparse ? 300 : 30;
                for (int step = 1; step <= steps; step++)
                {
                    CombatManager.ResetResponseBranches();
                    TimeScaleProtocolTests.SetTick(startTick + step);
                    var sw = Stopwatch.StartNew();
                    host.Space.AdvancePhysics(startTick + step);
                    sw.Stop();
                    ms += sw.Elapsed.TotalMilliseconds;
                    int r = Responses();
                    events += r;
                    if (r == 0) zero++;
                    total++;
                }
            }, startTick);
            return new Stats(zero, total, events, total > 0 ? ms / total : 0);
        }

        [Fact]
        public void ZeroResponseRatio_Sparse_vs_Dense()
        {
            var sparse = Run(true, 800, true);
            var dense = Run(false, 900, true);

            _out.WriteLine($"[R1] 稀疏 64 船 / 50 km / 300 步：零响应 {sparse.Zero}/{sparse.Total} = {100.0 * sparse.Zero / sparse.Total:F1}%  整步 {sparse.AvgMs:F3} ms  事件 {sparse.Events}");
            _out.WriteLine($"[R1] 密集 32 船 4×4×2 / 30 步：零响应 {dense.Zero}/{dense.Total} = {100.0 * dense.Zero / dense.Total:F1}%  整步 {dense.AvgMs:F3} ms  事件 {dense.Events}");

            Assert.True(sparse.Zero >= sparse.Total * 0.9,
                $"R1：稀疏场景零响应只有 {sparse.Zero}/{sparse.Total}（<90%）");
            Assert.True(dense.Zero <= dense.Total * 0.1,
                $"R1：密集场景零响应 {dense.Zero}/{dense.Total}（>10%，场景没构造出持续接触）");
        }

        [Fact]
        public void CollisionChainShare_Sparse_Differential()
        {
            var on = Run(true, 1000, true);
            var off = Run(true, 1100, false);
            double diff = on.AvgMs - off.AvgMs;
            double share = on.AvgMs > 0 ? diff / on.AvgMs : 0;

            _out.WriteLine($"[R1] 差分：碰撞开 {on.AvgMs:F3} ms vs 碰撞关 {off.AvgMs:F3} ms；碰撞链上界 {diff * 1000.0:F1} µs/步，占整步 {share * 100.0:F1}%");
            _out.WriteLine("[R1] 口径：差分含 SyncAllShipsToGrid/宽相/配对，不是纯宽相；负值=噪声");

            Assert.True(on.Total == 300 && off.Total == 300);
            Assert.True(double.IsFinite(diff) && double.IsFinite(share));
            Assert.True(off.AvgMs <= on.AvgMs * 1.05,
                $"R1：碰撞关反而更慢（{off.AvgMs:F3} vs {on.AvgMs:F3}），差分口径失效");
        }
    }
}
