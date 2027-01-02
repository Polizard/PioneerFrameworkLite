using System;
using System.Collections.Generic;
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
    /// **B：每步 part 几何缓存（组局部系）的证据台架**（2026-12-11）。
    ///
    /// 背景：2026-10 的“6 次收集”（`EnsurePartBoxes` 2 + 投影 2×2）在当前树（HEAD 049fee1）里
    /// **已不存在**——那两个函数没了，part 几何改由 `EnsureExactLocalParts` + 持久组局部 BVH 提供：
    ///   · 每步每组只做一次 `GroupPartsVersion` 校验；版本没变就直接复用；
    ///   · 版本 = partSetVersion / 件数 / entity.Position / **entity 相对组旋转**；
    ///     **组旋转不在版本里**（树在组体系，查询时施加）⇒ 船整体旋转不重建（比“键含 Rotation”更省）。
    ///
    /// 本台架钉死三件事：
    ///   1. 每步每组的实际重建次数 ≤1（首步 2、后续 0）；
    ///   2. 船整体旋转**不**触发重建；
    ///   3. **逐位等价**：强制每步重建 vs 走缓存，轨迹逐位相同（缓存不改结果）。
    ///
    /// `rotationShip` 现状（2026-12-11 证据）：全库只有构造/设计装配/调试生成会赋值
    /// （`SpacePart.cs:43` 默认值、`DesignPartAssembler.cs:153`、两个 Debug 生成器），
    /// **没有运行时改写点** ⇒ 不进版本号；若将来出现可动倾斜件，再把它的哈希并进 `GroupPartsVersion`
    ///（改一处，成本 O(件数)/步/组）。
    /// </summary>
    public class BGeometryCacheTests
    {
        private readonly ITestOutputHelper _out;
        public BGeometryCacheTests(ITestOutputHelper output) => _out = output;

        private const int PartCount = 256;
        private const double BaseX = 1e9 + 19900.0;
        private const double BaseY = -2e8;

        private sealed class Rig
        {
            public SpaceEntityGroup Group;
            public SpaceEntity Entity;
            public double X => Group.CurrentOrbit.positionSystem.v.x - BaseX;
            public double Vx => Group.CurrentOrbit.velocitySystem.v.x;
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
                positionSystem = (SystemVec3)new DVector3(BaseX + x, BaseY + y, 0),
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
            entity.SetRotation(DQuaternion.identity);
            var parts = new List<SpacePart>(PartCount);
            for (int i = 0; i < PartCount; i++)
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
            return new Rig { Group = group, Entity = entity };
        }

        private static void TinyGravity(SpaceAiRuntimeTestHost host)
        {
            var bodies = host.Game.GetComponent<CelestialBodyManager>();
            var table = (Dictionary<int, CelestialBodyInfo>)AccessTools
                .Field(typeof(CelestialBodyManager), "bodiesById").GetValue(bodies);
            table[0] = table[0] with { gravitationalParameter = 1e-100 };
        }

        private sealed class RunResult
        {
            public int[] Builds;
            public double FinalX, FinalVx;
        }

        /// <summary>每步重建计数（`ExactLocalPartsBuilds` 的增量）。</summary>
        private static RunResult RunScenario(double spinDegPerStep, int steps, bool forceRebuildEveryStep)
        {
            var result = new RunResult();
            TimeScaleProtocolTests.WithClock((host, _) =>
            {
                TinyGravity(host);
                var a = Ship(host, 0, 0);
                var b = Ship(host, 1.99, 0);   // 1 cm 挤压：保证走精确窄相
                if (spinDegPerStep != 0.0)
                    a.Group.angularVelocity = new DVector3(0, 0, spinDegPerStep * Math.PI / 180.0);

                var builds = new int[steps];
                for (int i = 1; i <= steps; i++)
                {
                    // 持续轻推：避免“贴靠静置对休眠”把窄相整条跳过（那样测的是“没调用”不是“缓存命中”）。
                    b.Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-0.5, 0, 0);
                    b.Group.OrbitDirty = true;
                    if (forceRebuildEveryStep)
                        a.Entity.SetParts(new List<SpacePart>(a.Entity.Parts));
                    CombatManager.ResetVoxelProbe();
                    TimeScaleProtocolTests.SetTick(100 + i);
                    host.Space.AdvancePhysics(100 + i);
                    builds[i - 1] = CombatManager.ExactLocalPartsBuilds;
                }
                result.Builds = builds;
                result.FinalX = a.X;
                result.FinalVx = b.Vx;
            }, 100);
            return result;
        }

        [Fact]
        public void StaticPair_BuildsOnceThenCached()
        {
            var r = RunScenario(0.0, 5, false);
            _out.WriteLine($"[B-cache] 静止 256 part 对：每步重建 = [{string.Join(", ", r.Builds)}]");
            Assert.Equal(2, r.Builds[0]);                     // 首步：每组各建一次
            for (int i = 1; i < r.Builds.Length; i++)
                Assert.Equal(0, r.Builds[i]);                 // 版本未变：0 次
        }

        [Fact]
        public void RotatingShip_DoesNotRebuild()
        {
            var r = RunScenario(10.0, 5, false);
            _out.WriteLine($"[B-cache] 旋转 10°/步的 256 part 对：每步重建 = [{string.Join(", ", r.Builds)}]");
            Assert.Equal(2, r.Builds[0]);
            for (int i = 1; i < r.Builds.Length; i++)
                Assert.Equal(0, r.Builds[i]);                 // 组旋转不进版本 ⇒ 旋转不重建
        }

        /// <summary>
        /// **失效路径**：运行时改件坐标必须让组局部 part 缓存失效。
        /// `MovePart` → `OnPartsChanged` → `InvalidateStats` → `partSetVersion++` ⇒ 版本变 ⇒ 下一步重建。
        /// 这条钉死“缓存会不会拿过时几何”——键不含 positionShip，但所有写入口都会推进版本号。
        /// </summary>
        [Fact]
        public void MovePart_InvalidatesCache_NextStepRebuildsExactlyOneGroup()
        {
            var builds = new int[4];
            double xBefore = double.NaN, xAfter = double.NaN;
            TimeScaleProtocolTests.WithClock((host, clock) =>
            {
                TinyGravity(host);
                var a = Ship(host, 0, 0);
                var b = Ship(host, 1.99, 0);
                for (int i = 1; i <= 4; i++)
                {
                    if (i == 3)
                    {
                        // 第 2 步与第 3 步之间改 A 的首件坐标（0.5 m）。
                        Assert.True(a.Entity.MovePart(1, new DVector3(0.5, 0, 0)));
                    }
                    b.Group.CurrentOrbit.velocitySystem = (SystemVec3)new DVector3(-0.5, 0, 0);
                    b.Group.OrbitDirty = true;
                    CombatManager.ResetVoxelProbe();
                    TimeScaleProtocolTests.SetTick(100 + i);
                    host.Space.AdvancePhysics(100 + i);
                    builds[i - 1] = CombatManager.ExactLocalPartsBuilds;
                }
                a.Entity.GetPartAabbSystem(0, out DVector3 min, out _);
                xBefore = min.x;
                a.Entity.GetLocalBounds(out DVector3 lmin, out _);
                xAfter = lmin.x;
            }, 100);

            _out.WriteLine($"[B-cache] MovePart 失效：每步重建 = [{string.Join(", ", builds)}] " +
                           $"，改件后 partAabb.min.x={xBefore:F3} localBounds.min.x={xAfter:F3}");
            Assert.Equal(2, builds[0]);
            Assert.Equal(0, builds[1]);
            Assert.Equal(1, builds[2]);      // 只有被改的 A 组重建；B 组仍命中
            Assert.Equal(0, builds[3]);
            // 件心 0→0.5、半宽 1 ⇒ 该件局部 min.x = −0.5（不是缓存旧几何的 0）。
            // 组局部 AABB 的 min.x 仍是 −1（其余 255 件没动）⇒ 也证明是"整体重建"而不是只改一件。
            Assert.Equal(-0.5, xBefore, 6);
            Assert.Equal(-1.0, xAfter, 6);
        }

        /// <summary>
        /// A 的姿态历史维护成本：稳态（不旋转）每群每步 = 一次字典读；只有姿态变了才写。
        /// 这里直接量 1000 群的最坏读路径，给出“每步多少 µs”的实数，而不是口头保证。
        /// </summary>
        [Fact]
        public void RotationHistory_MaintenanceCost_Per1000Groups()
        {
            const int groups = 1000;
            var dict = new Dictionary<int, (DQuaternion Prev, DQuaternion Last)>(groups);
            var keys = new int[groups];
            for (int i = 0; i < groups; i++)
            {
                keys[i] = i;
                dict[i] = (DQuaternion.identity, DQuaternion.identity);
            }
            DQuaternion q = DQuaternion.identity;
            for (int w = 0; w < 200; w++)
                for (int i = 0; i < groups; i++)
                    if (dict.TryGetValue(keys[i], out var r) && (r.Last != q || r.Prev != r.Last))
                        dict[keys[i]] = (r.Last, q);

            const int iters = 20000;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int writes = 0;
            for (int it = 0; it < iters; it++)
            {
                for (int i = 0; i < groups; i++)
                {
                    if (!dict.TryGetValue(keys[i], out var r)) continue;
                    if (r.Last != q || r.Prev != r.Last)
                    {
                        dict[keys[i]] = (r.Last, q);
                        writes++;
                    }
                }
            }
            sw.Stop();
            double nsPerGroupStep = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / (iters * (double)groups);
            _out.WriteLine($"[B-cache] 姿态历史维护：{nsPerGroupStep:F2} ns/群/步（1000 群 ⇒ " +
                           $"{nsPerGroupStep * groups / 1000.0:F1} µs/步）；稳态写入 {writes} 次");
            Assert.True(nsPerGroupStep < 500.0, $"姿态历史维护 {nsPerGroupStep:F1} ns/群/步（>500 ns 需重新评估）");
        }

        [Fact]
        public void ForceRebuildEveryStep_IsBitwiseIdentical()
        {
            // 缓存路径
            var cached = RunScenario(0.0, 6, false);
            // 强制每步重建（同一几何，只 bump partSetVersion）
            var rebuilt = RunScenario(0.0, 6, true);

            _out.WriteLine($"[B-cache] 缓存路径 每步重建=[{string.Join(", ", cached.Builds)}] " +
                           $"末 x={cached.FinalX:R} vx={cached.FinalVx:R}");
            _out.WriteLine($"[B-cache] 强建路径 每步重建=[{string.Join(", ", rebuilt.Builds)}] " +
                           $"末 x={rebuilt.FinalX:R} vx={rebuilt.FinalVx:R}");

            int rebuiltSum = 0, cachedSum = 0;
            for (int i = 0; i < rebuilt.Builds.Length; i++)
            {
                rebuiltSum += rebuilt.Builds[i];
                cachedSum += cached.Builds[i];
            }
            Assert.True(rebuiltSum >= 4,
                $"B-cache 台架失效：强建路径只重建了 {rebuiltSum} 次（样本不够）");
            Assert.True(rebuiltSum > cachedSum,
                $"B-cache 台架失效：强建路径总重建 {rebuiltSum} 不大于缓存路径 {cachedSum}");
            // 逐位等价：缓存与重建必须给出同一轨迹（double 精确相等）。
            Assert.Equal(rebuilt.FinalX, cached.FinalX);
            Assert.Equal(rebuilt.FinalVx, cached.FinalVx);
        }
    }
}
