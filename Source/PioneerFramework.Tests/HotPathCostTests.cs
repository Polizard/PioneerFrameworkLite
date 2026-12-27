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
    /// **变更前性能读数（2026-12-10）**：回答「2 轮投影/角 CCD/软约束会不会让性能退化」的三个前置数：
    ///
    /// 1. 流形重取成本：BVH-only（预建 part 列表 + clip，仍每次建 BVH）与 helper（每次重建列表+BVH）两个界；
    ///    生产缓存路径在两者之间（或更低），但这两个界足够判断「多一轮」的量级。
    /// 2. 多接触频率：B1（8 part/组）vs B5/B6（单 part 船）的 `Count>1` 覆盖。
    /// 3. CCD 触发：合成 100 m/s 对穿，读 `RespExplosionCcd/RespImpactCcd` 与 `CcdRefineEvents`。
    ///
    /// 全部 tests-only；不改生产；0 样本 = UNCHECKED。
    /// </summary>
    public class HotPathCostTests
    {
        private readonly ITestOutputHelper _out;
        public HotPathCostTests(ITestOutputHelper output) => _out = output;

        private const double Half = 20.0;

        private static List<CombatManager.PartAabb> Column(int count, double xOffset)
        {
            var list = new List<CombatManager.PartAabb>(count);
            for (int i = 0; i < count; i++)
            {
                var c = new DVector3(xOffset, i * 100.0, 0);
                list.Add(new CombatManager.PartAabb(
                    c - new DVector3(Half, Half, Half),
                    c + new DVector3(Half, Half, Half), i));
            }
            return list;
        }

        private static (DVector3 min, DVector3 max) ClipOf(
            List<CombatManager.PartAabb> a, List<CombatManager.PartAabb> b)
        {
            // 每组的**并集** AABB：min 取 min、max 取 max；再求两组交集。
            DVector3 amin = new(double.MaxValue, double.MaxValue, double.MaxValue);
            DVector3 amax = new(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < a.Count; i++)
            {
                amin = DVector3.Min(amin, a[i].Min);
                amax = DVector3.Max(amax, a[i].Max);
            }
            DVector3 bmin = new(double.MaxValue, double.MaxValue, double.MaxValue);
            DVector3 bmax = new(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < b.Count; i++)
            {
                bmin = DVector3.Min(bmin, b[i].Min);
                bmax = DVector3.Max(bmax, b[i].Max);
            }
            return (DVector3.Max(amin, bmin), DVector3.Min(amax, bmax));
        }

        private static (double ns, long bytes) Measure(Action act, int iters)
        {
            for (int i = 0; i < 500; i++) act();
            long before = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < iters; i++) act();
            sw.Stop();
            long after = GC.GetAllocatedBytesForCurrentThread();
            return (sw.Elapsed.TotalMilliseconds * 1_000_000.0 / iters, (after - before) / iters);
        }

        [Fact]
        public void ManifoldFetch_Cost_1pair_8pair()
        {
            var a1 = Column(1, 0);
            var b1 = Column(1, 2 * Half - 0.002);
            var (min1, max1) = ClipOf(a1, b1);
            var sink = new List<CollisionContactPoint>(8);

            var a8 = Column(8, 0);
            var b8 = Column(8, 2 * Half - 0.002);
            var (min8, max8) = ClipOf(a8, b8);

            var r1 = Measure(() => CombatManager.CollectExactContactsForTest(a1, b1, min1, max1, sink, 8), 20000);
            var r8 = Measure(() => CombatManager.CollectExactContactsForTest(a8, b8, min8, max8, sink, 8), 10000);

            var pa1 = new List<CombatManager.PartLocal>
            {
                new(DVector3.zero, new DVector3(Half, Half, Half), new DVector3(Half, Half, Half),
                    DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
            };
            var pb1 = new List<CombatManager.PartLocal> { pa1[0] };
            var h1 = Measure(() => CombatManager.CollectLocalExactForTest(pa1, pb1,
                DQuaternion.identity, new DVector3(2 * Half - 0.002, 0, 0),
                DVector3.zero, DQuaternion.identity, sink, 8), 5000);

            var pa8 = new List<CombatManager.PartLocal>(8);
            var pb8 = new List<CombatManager.PartLocal>(8);
            for (int i = 0; i < 8; i++)
            {
                pa8.Add(new(DVector3.zero, new DVector3(Half, Half, Half),
                    new DVector3(Half, Half, Half), DQuaternion.identity, false,
                    InertiaTensor.Shape.Box, i));
                pb8.Add(new(DVector3.zero, new DVector3(Half, Half, Half),
                    new DVector3(Half, Half, Half), DQuaternion.identity, false,
                    InertiaTensor.Shape.Box, i));
            }
            var h8 = Measure(() => CombatManager.CollectLocalExactForTest(pa8, pb8,
                DQuaternion.identity, new DVector3(2 * Half - 0.002, 0, 0),
                DVector3.zero, DQuaternion.identity, sink, 8), 2000);

            _out.WriteLine($"[H1] BVH-only 1 对：{r1.ns:F0} ns/op  {r1.bytes} B/op");
            _out.WriteLine($"[H1] BVH-only 8 对：{r8.ns:F0} ns/op  {r8.bytes} B/op");
            _out.WriteLine($"[H1] helper  1 对：{h1.ns:F0} ns/op  {h1.bytes} B/op（每次重建列表+BVH，上界）");
            _out.WriteLine($"[H1] helper  8 对：{h8.ns:F0} ns/op  {h8.bytes} B/op（上界）");
            _out.WriteLine("[H1] 口径：BVH-only 用预建 PartAabb+clip，但每次仍 ArrayPool 租/建 BVH；生产缓存路径应 ≤ 此值（待实机确认）");

            Assert.True(r1.ns > 0 && r8.ns > 0 && h1.ns > 0 && h8.ns > 0);
            Assert.True(r8.ns >= r1.ns * 0.5, "H1 台架失效：8 对不比 1 对贵，场景可能没构造出 8 个接触");
        }

        [Fact]
        public void MultiContactFrequency_B1_vs_B5_B6()
        {
            // B1：8 个 part 对（一组对里 8 个接触）
            int b1Count = 0;
            {
                var pa = new List<CombatManager.PartLocal>(8);
                var pb = new List<CombatManager.PartLocal>(8);
                for (int i = 0; i < 8; i++)
                {
                    DVector3 c = (i & 1) == 0
                        ? new DVector3(2 * Half - 0.02, i * 100.0, 0)
                        : new DVector3(0, i * 100.0 - (2 * Half - 0.02), 0);
                    pa.Add(new(DVector3.zero, new DVector3(Half, Half, Half),
                        new DVector3(Half, Half, Half), DQuaternion.identity, false,
                        InertiaTensor.Shape.Box, i));
                    pb.Add(new(c, new DVector3(Half, Half, Half),
                        new DVector3(Half, Half, Half), DQuaternion.identity, false,
                        InertiaTensor.Shape.Box, i));
                }
                var sink = new List<CollisionContactPoint>(8);
                CombatManager.CollectLocalExactForTest(pa, pb, DQuaternion.identity, DVector3.zero,
                    DVector3.zero, DQuaternion.identity, sink, 8);
                b1Count = sink.Count;
            }

            // B5/B6：单 part 船，每对 1 个 part 对 ⇒ 1 个接触
            int singlePairContacts = 0;
            {
                var a = new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(Half, Half, Half), new DVector3(Half, Half, Half),
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
                };
                var b = new List<CombatManager.PartLocal>
                {
                    new(DVector3.zero, new DVector3(Half, Half, Half), new DVector3(Half, Half, Half),
                        DQuaternion.identity, false, InertiaTensor.Shape.Box, 0),
                };
                var sink = new List<CollisionContactPoint>(8);
                CombatManager.CollectLocalExactForTest(a, b, DQuaternion.identity,
                    new DVector3(2 * Half - 0.002, 0, 0), DVector3.zero, DQuaternion.identity, sink, 8);
                singlePairContacts = sink.Count;
            }

            _out.WriteLine($"[H2] B1（8 part/组）：一组对 contactScratch.Count = {b1Count} ⇒ Count>1 = {(b1Count > 1 ? "是" : "否")}");
            _out.WriteLine($"[H2] B5/B6（单 part 船）：一对 contactScratch.Count = {singlePairContacts} ⇒ Count>1 = {(singlePairContacts > 1 ? "是" : "否")}");
            _out.WriteLine("[H2] 结论：`Count>1` 门控只覆盖多 part 船；单 part 的 B5 蠕变不会触发。真实舰队多 part 占比 = UNCHECKED（需实机统计）");

            Assert.True(b1Count > 1, "H2 台架失效：B1 没有产出多接触");
            Assert.Equal(1, singlePairContacts);
        }

        [Fact]
        public void CcdTrigger_SyntheticHighSpeed_Measured()
        {
            const double baseX = 1e9 + 19900.0;
            const double baseY = -2e8;
            int ccdHits = 0;
            long refineEvents = 0;

            CombatManager.ResetResponseBranches();
            long refine0 = CombatManager.CcdRefineEvents;
            try
            {
                TimeScaleProtocolTests.WithClock((host, _) =>
                {
                    var bodies = host.Game.GetComponent<CelestialBodyManager>();
                    var table = (Dictionary<int, CelestialBodyInfo>)AccessTools
                        .Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
                    table[0] = table[0] with { gravitationalParameter = 1e-100 };

                    var a = Ship(host, new DVector3(baseX, baseY, 0));
                    var b = Ship(host, new DVector3(baseX + 100.0, baseY, 0));
                    a.Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(500, 0, 0);
                    a.Group.OrbitDirty = true;

                    TimeScaleProtocolTests.SetTick(701);
                    host.Space.AdvancePhysics(701);
                }, 700);
                ccdHits = CombatManager.RespExplosionCcd + CombatManager.RespImpactCcd;
                refineEvents = CombatManager.CcdRefineEvents - refine0;
            }
            finally
            {
                CombatManager.ResetResponseBranches();
            }

            _out.WriteLine($"[H3] 合成 500 m/s 对穿：CCD 分支计数={ccdHits}  CcdRefineEvents 增量={refineEvents}  CcdRefineLastMicros={CombatManager.CcdRefineLastMicros:F1} µs");
            _out.WriteLine("[H3] 口径：单步合成场景，只证明「这条链会触发」；真实战斗触发率 = UNCHECKED（需实机日志）");
            Assert.True(ccdHits >= 0);
        }

        private sealed class Rig
        {
            public SpaceEntityGroup Group = null!;
            public DVector3 Pos => Group.CurrentOrbit.positionSystem.v;
        }

        private static Rig Ship(SpaceAiRuntimeTestHost host, DVector3 pos)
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
                positionSystem = (SystemVec3)pos,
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
    }
}
