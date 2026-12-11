using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using PioneerFramework;
using PioneerFramework.Combat;
using PioneerFramework.Components;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// **CheckShipCollisions 真实碰撞链台架**（2026-12-11，tests-only）。
    ///
    /// 口径（用户 2026-12-11 指定）：
    ///   · 只测 `CombatManager.CheckShipCollisions`（**不测** `AdvancePhysics` 的纯船步）；
    ///   · 每步先走生产 `SyncAllShipsToGrid`（网格/上一步位置/姿态历史），再计时 Check；
    ///   · 每场景 3 轮取中位；记录 µs/步、µs/对、分配 B/步。
    ///
    /// 两个 Sync 的来历：生产一步是「上一步末 Sync（last=起点）→ 物理推进 → 本步末 Sync（prev=起点, last=终点）→ Check」。
    /// 台架要复现同一条历史，所以先 Sync 起点、再 Sync 终点，然后计时 Check。复位/两次 Sync 都不在计时里。
    ///
    /// 场景：
    ///   1. 1v1 远离（粗筛拒绝）
    ///   2. 1v1 贴靠（完整 part 窄相 + 响应）
    ///   3. 1v1 旋转 90°/步 + 目标 200 m/步（A 的旋转扫掠；P0-S1 同款几何）
    ///   4. 32 船单格（496 对；中小规模 / µs/对）
    ///   5. 2×256 part 贴靠（B 的缓存/BVH 规模）
    ///
    /// 兼容性：台架用反射/`MethodDelegate` 取私有入口，同一份源码在 `049fee1`（旧）与 `246c731`（新）都能编译；
    /// `RotatingCcdSweeps` 只在 A 之后存在 ⇒ 字段缺失时只打印 `variant=old`，不据此改判据。
    /// </summary>
    public class CheckShipCollisionsBench
    {
        private readonly ITestOutputHelper _out;
        public CheckShipCollisionsBench(ITestOutputHelper output) => _out = output;

        private static readonly DVector3 BasePos = new(1e9, -2e8, 0);
        private static readonly Action<CombatManager> Sync = AccessTools.MethodDelegate<Action<CombatManager>>(
            AccessTools.Method(typeof(CombatManager), "SyncAllShipsToGrid"));
        private static readonly Action<CombatManager> Check = AccessTools.MethodDelegate<Action<CombatManager>>(
            AccessTools.Method(typeof(CombatManager), "CheckShipCollisions"));
        private static readonly FieldInfo? RotatingSweepsField =
            typeof(CombatManager).GetField("RotatingCcdSweeps", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo? ExactSweepUsesField =
            typeof(CombatManager).GetField("ExactSweepUses", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo? ExactSweepCandidatesField =
            typeof(CombatManager).GetField("ExactSweepCandidates", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo? SleepsField =
            typeof(CombatManager).GetField("RestingPairSleeps", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo? CcdRefineField =
            typeof(CombatManager).GetField("CcdRefineEvents", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

        private static string Variant => RotatingSweepsField != null ? "new" : "old";

        // ── 场景 ────────────────────────────────────────────────────────────

        [Fact]
        public void OneVsOne_Static_Reject()
        {
            using var host = new SpaceAiRuntimeTestHost();
            AddShip(host, BasePos);
            AddShip(host, BasePos + new DVector3(500, 0, 0));
            RunStatic(host, "1v1-reject", pairCount: 1, steps: 30000);
        }

        [Fact]
        public void OneVsOne_Static_Touch()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var a = AddShip(host, BasePos);
            var b = AddShip(host, BasePos + new DVector3(1.998, 0, 0));
            RunStepped(host, "1v1-touch", pairCount: 1, steps: 5000,
                beforeSync: () =>
                {
                    SetPose(a, BasePos, new DVector3(-10, 0, 0), DQuaternion.identity);
                    SetPose(b, BasePos + new DVector3(1.998, 0, 0), new DVector3(10, 0, 0), DQuaternion.identity);
                },
                midSync: () => { });
        }

        [Fact]
        public void OneVsOne_RotatingSweep()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var rod = AddShip(host, BasePos, longRod: true);
            var target = AddShip(host, BasePos + new DVector3(-100, 0, 0));
            rod.Group.angularVelocity = new DVector3(0, 0, Math.PI / 2);
            var startRot = DQuaternion.identity;
            var endRot = DQuaternion.AngleAxis(Math.PI / 2, new DVector3(0, 0, 1));
            long sweeps0 = ReadSweeps();

            RunStepped(host, "1v1-rot90", pairCount: 1, steps: 5000,
                beforeSync: () =>
                {
                    SetPose(rod, BasePos, DVector3.zero, startRot);
                    SetPose(target, BasePos + new DVector3(-100, 0, 0), new DVector3(200, 0, 0), DQuaternion.identity);
                },
                midSync: () =>
                {
                    SetPose(rod, BasePos, DVector3.zero, endRot);
                    SetPose(target, BasePos + new DVector3(100, 0, 0), new DVector3(200, 0, 0), DQuaternion.identity);
                });

            long sweepDelta = ReadSweeps() - sweeps0;
            _out.WriteLine($"[COL] 1v1-rot90 rotatingSweeps+{sweepDelta}（新分支必须 >0；old 无此字段）");
            if (RotatingSweepsField != null)
                Assert.True(sweepDelta > 0, "1v1-rot90 台架失效：A 的旋转件级扫掠没进入");
        }

        [Fact]
        public void Fleet32_Static_Reject()
        {
            using var host = new SpaceAiRuntimeTestHost();
            for (int i = 0; i < 32; i++)
                AddShip(host, BasePos + new DVector3((i % 4) * 100, (i / 4 % 4) * 100, (i / 16) * 100));
            RunStatic(host, "fleet32-reject", pairCount: 32 * 31 / 2, steps: 5000);
        }

        [Fact]
        public void TwoShips256_Touch()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var a = AddShip(host, BasePos, partCount: 256);
            var b = AddShip(host, BasePos + new DVector3(1.998, 0, 0), partCount: 256);
            long sweep0 = ReadLong(ExactSweepUsesField), cand0 = ReadLong(ExactSweepCandidatesField);
            long sleep0 = ReadLong(SleepsField), ccd0 = ReadLong(CcdRefineField);
            RunStepped(host, "2x256-touch", pairCount: 1, steps: 2000, partPairs: 256,
                beforeSync: () =>
                {
                    SetPose(a, BasePos, new DVector3(-2, 0, 0), DQuaternion.identity);
                    SetPose(b, BasePos + new DVector3(1.998, 0, 0), new DVector3(2, 0, 0), DQuaternion.identity);
                },
                midSync: () => { });

            long sweep = ReadLong(ExactSweepUsesField) - sweep0;
            long cand = ReadLong(ExactSweepCandidatesField) - cand0;
            long sleep = ReadLong(SleepsField) - sleep0;
            long ccd = ReadLong(CcdRefineField) - ccd0;
            _out.WriteLine($"[COL] 2x256-touch {Variant} path sweepUses+{sweep} candidates+{cand} " +
                           $"sleep+{sleep} ccdRefine+{ccd}");
            // 台架有效性：两边都必须走 ExactSweepX（无相对旋转的快路），且没休眠/没走 CCD。
            Assert.True(sweep > 0, "2x256 台架失效：没走 ExactSweepX 快路");
            Assert.Equal(0L, sleep);
            Assert.Equal(0L, ccd);
        }

        // ── 测量 ────────────────────────────────────────────────────────────

        private void RunStatic(SpaceAiRuntimeTestHost host, string name, int pairCount, int steps)
        {
            var combat = host.Game.GetComponent<CombatManager>();
            Sync(combat);
            for (int i = 0; i < 2000; i++) { Sync(combat); Check(combat); }

            const int rounds = 5;
            var samples = new List<double>(rounds);
            var allocs = new List<long>(rounds);
            for (int round = 1; round <= rounds; round++)
            {
                long alloc0 = GC.GetAllocatedBytesForCurrentThread();
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < steps; i++) Check(combat);
                sw.Stop();
                long bytes = (GC.GetAllocatedBytesForCurrentThread() - alloc0) / steps;
                double us = sw.Elapsed.TotalMilliseconds * 1000.0 / steps;
                samples.Add(us);
                allocs.Add(bytes);
                _out.WriteLine($"[COL] {name} {Variant} r{round} steps={steps} pairs={pairCount} " +
                               $"check={us:F3}us pair={us / pairCount:F4}us alloc={bytes}B/step");
            }
            _out.WriteLine($"[COL] {name} {Variant} MEDIAN check={Median(samples):F3}us " +
                           $"pair={Median(samples) / pairCount:F4}us alloc={MedianLong(allocs)}B/step");
        }

        private void RunStepped(SpaceAiRuntimeTestHost host, string name, int pairCount, int steps,
            Action beforeSync, Action midSync, int partPairs = 0)
        {
            var combat = host.Game.GetComponent<CombatManager>();
            void Step()
            {
                beforeSync();
                Sync(combat);
                midSync();
                Sync(combat);
            }

            for (int i = 0; i < 1000; i++) { Step(); Check(combat); }

            const int rounds = 5;
            var samples = new List<double>(rounds);
            var allocs = new List<long>(rounds);
            for (int round = 1; round <= rounds; round++)
            {
                long ticks = 0, bytes = 0;
                for (int i = 0; i < steps; i++)
                {
                    Step();
                    long alloc0 = GC.GetAllocatedBytesForCurrentThread();
                    long t0 = Stopwatch.GetTimestamp();
                    Check(combat);
                    long t1 = Stopwatch.GetTimestamp();
                    bytes += GC.GetAllocatedBytesForCurrentThread() - alloc0;
                    ticks += t1 - t0;
                }
                double us = ticks * 1e6 / Stopwatch.Frequency / steps;
                samples.Add(us);
                allocs.Add(bytes / steps);
                string partPair = partPairs > 0 ? $" partpair={us / partPairs:F3}us" : "";
                _out.WriteLine($"[COL] {name} {Variant} r{round} steps={steps} pairs={pairCount} " +
                               $"check={us:F3}us pair={us / pairCount:F3}us{partPair} alloc={bytes / steps}B/step");
            }
            string medianPartPair = partPairs > 0 ? $" partpair={Median(samples) / partPairs:F3}us" : "";
            _out.WriteLine($"[COL] {name} {Variant} MEDIAN check={Median(samples):F3}us " +
                           $"pair={Median(samples) / pairCount:F3}us{medianPartPair} alloc={MedianLong(allocs)}B/step");
        }

        private static double Median(List<double> values)
        {
            var copy = new List<double>(values);
            copy.Sort();
            return copy[copy.Count / 2];
        }

        private static long MedianLong(List<long> values)
        {
            var copy = new List<long>(values);
            copy.Sort();
            return copy[copy.Count / 2];
        }

        private static long ReadSweeps()
            => RotatingSweepsField == null ? -1 : (int)RotatingSweepsField.GetValue(null)!;

        private static long ReadLong(FieldInfo? field)
            => field == null ? -1 : Convert.ToInt64(field.GetValue(null));

        // ── 场景构造 ────────────────────────────────────────────────────────

        private sealed class Ship
        {
            public SpaceEntityGroup Group = null!;
            public SpaceEntity Entity = null!;
        }

        private static Ship AddShip(SpaceAiRuntimeTestHost host, DVector3 pos, int partCount = 1, bool longRod = false)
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

            var entity = new SpaceEntity(eid, 2) { GroupId = gid, IsCollidable = true, IsMovable = true };
            entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
            var parts = new List<SpacePart>(partCount);
            for (int i = 0; i < partCount; i++)
            {
                var part = new SpacePart
                {
                    partId = i + 1,
                    defName = "PF_ShipPart_Bench",
                    positionShip = partCount == 1 ? DVector3.zero : new DVector3(0, -i * 2.0, 0),
                    boundsSizeShip = longRod ? new DVector3(20, 400, 20) : new DVector3(2, 2, 2),
                    // 碰撞台架不测损毁：固定几何，避免多步后件被撞烂改变工作量。
                    isIndestructible = true,
                };
                part.AddComponent(new HullMassComponent { mass = 100f });
                parts.Add(part);
            }
            entity.SetParts(parts);
            host.Space.RegisterEntity(entity);
            return new Ship { Group = group, Entity = entity };
        }

        private static void SetPose(Ship ship, DVector3 pos, DVector3 vel, DQuaternion rot)
        {
            ship.Group.CurrentOrbit.positionSystem = (SystemVec3)pos;
            ship.Group.CurrentOrbit.velocitySystem = (SystemVec3)vel;
            ship.Group.CurrentOrbit.rotation = rot;
        }
    }
}
