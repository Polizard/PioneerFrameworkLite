using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using PioneerFramework.Components;
using Xunit;
using Xunit.Abstractions;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 2026-12-24/25 台架（仅测试、不改生产）：评估「T1 统一/退役到 T2」的性能代价。
    /// 对比：T1（`GetGroupAeroShape` + 3 轴旋转 + `AeroDrag.Accel`） vs T2 精确盒 `TryEvaluate`、
    /// T2 重烘/分配、每步维护、每群表内存。
    /// 读数 Release best-of；不设跨机硬阈值。
    /// ⚠ 每个测量请用 `--filter` 单独起进程跑（同进程先后测 T1/T2 热路径时，运行时/分层 JIT 状态会让
    ///   第二个动作假性 +~160ns；隔离运行稳定：T2 精确路径 ~67ns、T1 1 part ~19ns；见 2026-12-25 记录）。
    /// </summary>
    public class AeroUnificationBenchTests
    {
        private readonly ITestOutputHelper _output;
        private static double sink;

        public AeroUnificationBenchTests(ITestOutputHelper output) => _output = output;

        private static readonly System.Reflection.MethodInfo PrepareMi =
            AccessTools.Method(typeof(SpaceGameComp), "PrepareGroupAeroTables")!;
        private static readonly System.Reflection.MethodInfo ShapeMi =
            AccessTools.Method(typeof(SpaceGameComp), "GetGroupAeroShape")!;

        private static readonly Action<SpaceGameComp> Prepare =
            (Action<SpaceGameComp>)PrepareMi.CreateDelegate(typeof(Action<SpaceGameComp>));
        private static readonly Func<SpaceGameComp, SpaceEntityGroup, AeroShape> GetShape =
            (Func<SpaceGameComp, SpaceEntityGroup, AeroShape>)ShapeMi.CreateDelegate(
                typeof(Func<SpaceGameComp, SpaceEntityGroup, AeroShape>));

        private const double Rho = 1.225;
        private const double Sound = 340.0;
        private const double Mass = 1000.0;
        private const double Dt = 1.0 / 30.0;
        private const int MaintN = 256;

        private static readonly DVector3 VAir = new DVector3(30.0, 20.0, 90.0);
        private static readonly DQuaternion BenchRot = DQuaternion.AngleAxis(0.3, DVector3.up);

        private static SpaceEntityGroup MakeGroup(SpaceAiRuntimeTestHost host, int partCount, bool useTable,
            out SpacePart firstPart)
        {
            var group = new SpaceEntityGroup(host.Space.AllocGroupId(), 2)
            {
                CelestialBodyId = 0, IsActive = true, IsMovable = true, IsCollidable = false,
                useAeroTable = useTable, aeroInMediumThisStep = true,
            };
            host.Space.RegisterGroup(group);
            var entity = new SpaceEntity(host.Space.AllocEntityId(), 2)
            {
                GroupId = group.GroupId, IsMovable = true, IsAffectedByGravity = false,
            };
            var parts = new List<SpacePart>(partCount);
            for (int i = 0; i < partCount; i++)
            {
                var part = new SpacePart
                {
                    partId = i + 1, defName = "PF_Bench",
                    positionShip = partCount == 1 ? DVector3.zero : new DVector3(i * 4.0, 0.0, 0.0),
                    boundsSizeShip = new DVector3(4, 2, 6), hp = 100f,
                };
                part.AddComponent(new HullMassComponent { mass = 1000f / partCount });
                parts.Add(part);
            }
            entity.SetParts(parts);
            host.Space.RegisterEntity(entity);
            firstPart = parts[0];
            return group;
        }

        private static void EvalT1(SpaceGameComp space, SpaceEntityGroup group)
        {
            var shape = GetShape(space, group);
            var axF = DVector3.Rotate(DVector3.forward, BenchRot);
            var axL = DVector3.Rotate(DVector3.left, BenchRot);
            var axU = DVector3.Rotate(DVector3.up, BenchRot);
            sink += AeroDrag.Accel(Rho, VAir, shape, axF, axL, axU, Mass).magnitude;
        }

        private static void EvalT2(GroupAeroTable table)
        {
            table.TryEvaluate(VAir, BenchRot, Rho, Sound, Mass, Dt, DVector3.zero,
                DVector3.zero, out var a, out var t);
            sink += a.magnitude + t.magnitude;
        }

        private static (double ns, long bytes) MeasureT1(SpaceGameComp space, SpaceEntityGroup group,
            int warmup, int iters, int reps)
        {
            for (int i = 0; i < warmup; i++) EvalT1(space, group);
            double best = double.MaxValue;
            long minBytes = long.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++) EvalT1(space, group);
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                double ns = (t1 - t0) * 1e9 / Stopwatch.Frequency / iters;
                if (ns < best) best = ns;
                long bytes = (a1 - a0) / iters;
                if (bytes < minBytes) minBytes = bytes;
            }
            return (best, minBytes);
        }

        private static (double ns, long bytes) MeasureT2(GroupAeroTable table, int warmup, int iters, int reps)
        {
            for (int i = 0; i < warmup; i++) EvalT2(table);
            double best = double.MaxValue;
            long minBytes = long.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++) EvalT2(table);
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                double ns = (t1 - t0) * 1e9 / Stopwatch.Frequency / iters;
                if (ns < best) best = ns;
                long bytes = (a1 - a0) / iters;
                if (bytes < minBytes) minBytes = bytes;
            }
            return (best, minBytes);
        }

        private static (double ns, long bytes) MeasurePrepare(SpaceGameComp space, int warmup, int iters, int reps)
        {
            for (int i = 0; i < warmup; i++) Prepare(space);
            double best = double.MaxValue;
            long minBytes = long.MaxValue;
            for (int r = 0; r < reps; r++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < iters; i++) Prepare(space);
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                double ns = (t1 - t0) * 1e9 / Stopwatch.Frequency / iters;
                if (ns < best) best = ns;
                long bytes = (a1 - a0) / iters;
                if (bytes < minBytes) minBytes = bytes;
            }
            return (best, minBytes);
        }

        [Fact]
        public void HotPath_T1_Only()
        {
            foreach (int parts in new[] { 1, 16, 64, 256 })
            {
                using var host = new SpaceAiRuntimeTestHost();
                var t1 = MakeGroup(host, parts, useTable: false, out _);
                int iters = parts == 1 ? 200_000 : parts <= 16 ? 100_000 : parts <= 64 ? 50_000 : 20_000;
                var (ns, bytes) = MeasureT1(host.Space, t1, 5000, iters, 5);
                _output.WriteLine($"HotPath T1 parts={parts}: {ns:F1} ns/call, {bytes} B/call");
            }
        }

        [Fact]
        public void HotPath_T2_Only()
        {
            sink = 0.0;
            foreach (int parts in new[] { 1, 16, 64, 256 })
            {
                using var host = new SpaceAiRuntimeTestHost();
                var group = MakeGroup(host, parts, useTable: true, out _);
                Prepare(host.Space);
                Assert.NotNull(group.aeroTable);
                int iters = parts == 1 ? 200_000 : parts <= 16 ? 100_000 : parts <= 64 ? 50_000 : 20_000;
                var (ns, bytes) = MeasureT2(group.aeroTable!, 5000, iters, 5);
                _output.WriteLine($"HotPath T2 parts={parts}: {ns:F1} ns/call, {bytes} B/call");
            }
        }

        [Fact]
        public void BakeCost_T2_PerGroup_GeometryChange()
        {
            foreach (int parts in new[] { 1, 16, 256 })
            {
                using var host = new SpaceAiRuntimeTestHost();
                var group = MakeGroup(host, parts, useTable: true, out var firstPart);
                Prepare(host.Space);
                Assert.NotNull(group.aeroTable);

                int iters = parts == 1 ? 200 : parts <= 16 ? 100 : 20;
                long bytes = 0;
                double bestUs = double.MaxValue;
                for (int r = 0; r < 3; r++)
                {
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    long t0 = Stopwatch.GetTimestamp();
                    for (int i = 0; i < iters; i++)
                    {
                        firstPart.NotifyGeometryChanged();
                        Prepare(host.Space);
                    }
                    long t1 = Stopwatch.GetTimestamp();
                    long a1 = GC.GetAllocatedBytesForCurrentThread();
                    double us = (t1 - t0) * 1e6 / Stopwatch.Frequency / iters;
                    if (us < bestUs) bestUs = us;
                    bytes = (a1 - a0) / iters;
                }
                _output.WriteLine($"Bake T2 parts={parts}: {bestUs:F1} µs/rebake, {bytes} B/rebake (T1: 0 bake, 0 B)");
            }
        }

        [Fact]
        public void Maintenance_T1_Only()
        {
            using var host = new SpaceAiRuntimeTestHost();
            // Phase 3 后 T1 只服务 IsDebris：用碎片组测 T1 跳过路径。
            for (int i = 0; i < MaintN; i++)
            {
                MakeGroup(host, 1, useTable: false, out _).debrisExpireTick = 100.0;
            }
            Prepare(host.Space);
            var (ns, bytes) = MeasurePrepare(host.Space, 20, 200, 3);
            _output.WriteLine($"Maintenance T1(debris) N={MaintN}: {ns / MaintN:F1} ns/group/step, {bytes} B/step");
        }

        [Fact]
        public void Maintenance_Vacuum_T2Skipped()
        {
            using var host = new SpaceAiRuntimeTestHost();
            for (int i = 0; i < MaintN; i++)
            {
                // useAeroTable 真：Phase3 对象类已是 T2；但不在大气介质内 ⇒ 不建/不维护表。
                var g = MakeGroup(host, 1, useTable: true, out _);
                g.aeroInMediumThisStep = false;
            }
            Prepare(host.Space);
            var (ns, bytes) = MeasurePrepare(host.Space, 20, 200, 3);
            _output.WriteLine($"Maintenance vacuum(T2 skipped) N={MaintN}: {ns / MaintN:F1} ns/group/step, {bytes} B/step");
        }

        [Fact]
        public void Maintenance_T2_Only()
        {
            using var host = new SpaceAiRuntimeTestHost();
            for (int i = 0; i < MaintN; i++) MakeGroup(host, 1, useTable: true, out _);
            Prepare(host.Space);
            var (ns, bytes) = MeasurePrepare(host.Space, 20, 200, 3);
            _output.WriteLine($"Maintenance T2 N={MaintN}: {ns / MaintN:F1} ns/group/step, {bytes} B/step");
        }

        [Fact]
        public void TableMemory_Box_And_Empty()
        {
            var box = new AeroBoxElement(DVector3.zero, DVector3.right, DVector3.up, DVector3.forward,
                0.35 * 2 * 6, 0.35 * 4 * 6, 0.35 * 4 * 2);
            const int M = 1024;
            var tables = new GroupAeroTable?[M];
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < M; i++)
            {
                Assert.True(GroupAeroTable.TryBuild(in box, i, out var t));
                tables[i] = t;
            }
            long t1 = Stopwatch.GetTimestamp();
            long a1 = GC.GetAllocatedBytesForCurrentThread();
            _output.WriteLine(
                $"Table memory box: {M} tables {((a1 - a0) / 1024.0 / 1024.0):F2} MB total, " +
                $"{((a1 - a0) / M)} B/table, build {(t1 - t0) * 1e3 / Stopwatch.Frequency / M:F2} ms/table");
            GC.KeepAlive(tables);

            var empties = new GroupAeroTable?[M];
            a0 = GC.GetAllocatedBytesForCurrentThread();
            t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < M; i++) empties[i] = GroupAeroTable.Empty(i);
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetAllocatedBytesForCurrentThread();
            _output.WriteLine(
                $"Table memory Empty: {M} tables {((a1 - a0) / 1024.0 / 1024.0):F2} MB total, " +
                $"{((a1 - a0) / M)} B/table, build {(t1 - t0) * 1e3 / Stopwatch.Frequency / M:F2} ms/table (T1: 0 B)");
            GC.KeepAlive(empties);
        }
    }
}
