using System;
using System.Collections.Generic;
using System.Diagnostics;
using PioneerFramework;
using PioneerFramework.Combat;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **B 预研：删 6 次 part 几何重建的函数级测量**（2026-12-11，tests-only）。
    ///
    /// 生产 6 次收集（`EnsurePartBoxes` 2 + 投影 2×2）是私有函数；这里用
    /// `CombatManager.CollectLocalParts`（精确窄相的“part 几何重建”入口）做**代理**：
    /// 256 part、同一组，测 1 次 vs 6 次的 µs。
    ///
    /// 口径：代理 ≠ 生产 6 次收集（函数不同、缓存不同）；只回答「重复重建 part 几何的量级」。
    /// </summary>
    public class CollectionCacheBench
    {
        private readonly ITestOutputHelper _out;
        public CollectionCacheBench(ITestOutputHelper output) => _out = output;

        [Fact]
        public void CollectLocalParts_1x_vs_6x()
        {
            double oneUs = 0, sixUs = 0;
            int count = 0;

            TimeScaleProtocolTests.WithClock((host, _) =>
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
                    positionSystem = (SystemVec3)new DVector3(1e9, -2e8, 0),
                    velocitySystem = (SystemVec3)DVector3.zero,
                    rotation = DQuaternion.identity,
                };
                host.Space.RegisterGroup(group);

                var entity = new SpaceEntity(eid, 2)
                {
                    GroupId = gid,
                    IsCollidable = true,
                    IsMovable = true,
                    IsAffectedByGravity = false,
                    HasMap = false,
                    CanInteract = false,
                };
                entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
                var parts = new List<SpacePart>(256);
                for (int i = 0; i < 256; i++)
                {
                    parts.Add(new SpacePart
                    {
                        partId = i + 1,
                        positionShip = new DVector3(0, -i * 2.0, 0),
                        boundsSizeShip = new DVector3(2, 2, 2),
                    });
                }
                entity.SetParts(parts);
                host.Space.RegisterEntity(entity);
                group.AddEntity(eid);

                var sink = new List<CombatManager.PartLocal>(256);
                for (int i = 0; i < 100; i++)
                    CombatManager.CollectLocalParts(group, host.Space, DQuaternion.identity, sink);

                const int iters = 2000;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < iters; i++)
                    CombatManager.CollectLocalParts(group, host.Space, DQuaternion.identity, sink);
                sw.Stop();
                oneUs = sw.Elapsed.TotalMilliseconds * 1000.0 / iters;

                const int iters6 = 400;
                sw.Restart();
                for (int i = 0; i < iters6; i++)
                {
                    for (int k = 0; k < 6; k++)
                        CombatManager.CollectLocalParts(group, host.Space, DQuaternion.identity, sink);
                }
                sw.Stop();
                sixUs = sw.Elapsed.TotalMilliseconds * 1000.0 / iters6;
                count = sink.Count;
            }, 1200);

            _out.WriteLine($"[B-collect] 256 part：1 次 {oneUs:F2} µs；6 次 {sixUs:F2} µs；省 {(sixUs - oneUs):F2} µs/步（{(sixUs > 0 ? (sixUs - oneUs) / sixUs * 100 : 0):F1}%）");
            _out.WriteLine($"[B-collect] 口径：CollectLocalParts 代理，不是生产 EnsurePartBoxes/CollectPartAabbs；只作量级参考；采样后 count={count}");

            Assert.True(count == 256);
            Assert.True(oneUs > 0);
            Assert.True(sixUs > oneUs * 4, "B-collect 台架失效：6 次不比 1 次贵 4×，场景没构造出重复重建");
        }
    }
}
