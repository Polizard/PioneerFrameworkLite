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
    /// 体素盒 vs 旧 part 路径的**同几何台架**（2026-11-28）。
    ///
    /// 口径：同一组零件、同一重叠位姿，分别计时
    ///   · 旧路径：每步重建 part AABB（`CollectPartsAt` 的等价物）+ `CollectPartContacts`（clip 裁剪 + 逐对 SAT）
    ///   · 盒路径：`VoxelShipSource.Build`（只在拓扑变化时付一次）+ 缓存盒集 + `VoxelBoxCollision.Resolve`
    /// 每个场景都报 avg / p95 / 单次分配字节。计时含 warmup 3 次，样本 30。
    /// </summary>
    public class VoxelVsPartBench
    {
        private readonly ITestOutputHelper _out;
        public VoxelVsPartBench(ITestOutputHelper output) => _out = output;

        private const int Iters = 30;

        private static SpacePart Cube(int id, double x, double y, double z, double size)
            => BoxPart(id, x, y, z, size, size, size);

        private static SpacePart BoxPart(int id, double x, double y, double z, double sx, double sy, double sz)
            => new SpacePart
            {
                partId = id,
                defName = "PF_ShipPart_Cube",
                positionShip = new DVector3(x, y, z),
                boundsSizeShip = new DVector3(sx, sy, sz),
                hp = 100f,
            };

        /// <summary>256 件紧凑船：8×8×4 个 2 m 立方，间距 2.2 m。</summary>
        private static List<SpacePart> Compact256()
        {
            var parts = new List<SpacePart>(256);
            int id = 1;
            for (int z = 0; z < 4; z++)
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                        parts.Add(Cube(id++, x * 2.2 + 1.0, y * 2.2 + 1.0, z * 2.2 + 1.0, 2.0));
            return parts;
        }

        /// <summary>B7 长船：40×40×40 舱盒 + 255 个 2 m 级，沿 −Z 堆。</summary>
        private static List<SpacePart> LongShip()
        {
            var parts = new List<SpacePart>(256) { Cube(1, 0, 0, 0, 40.0) };
            for (int i = 1; i <= 255; i++) parts.Add(Cube(i + 1, 0, 0, -i * 2.2, 2.0));
            return parts;
        }

        private static void Extents(List<SpacePart> parts, out DVector3 min, out DVector3 max)
        {
            min = new DVector3(double.MaxValue, double.MaxValue, double.MaxValue);
            max = new DVector3(double.MinValue, double.MinValue, double.MinValue);
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var h = p.boundsSizeShip * 0.5;
                var lo = p.positionShip - h;
                var hi = p.positionShip + h;
                if (lo.x < min.x) min.x = lo.x;
                if (lo.y < min.y) min.y = lo.y;
                if (lo.z < min.z) min.z = lo.z;
                if (hi.x > max.x) max.x = hi.x;
                if (hi.y > max.y) max.y = hi.y;
                if (hi.z > max.z) max.z = hi.z;
            }
        }

        /// <summary>等价于生产每步的 part AABB 重建（船体系 → 世界系，姿态 identity）。</summary>
        private static void BuildPartAabbs(List<SpacePart> parts, DVector3 shipPos, List<CombatManager.PartAabb> into)
        {
            into.Clear();
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                var center = shipPos + p.positionShip;
                var half = p.boundsSizeShip * 0.5;
                into.Add(new CombatManager.PartAabb(center, half, p.rotationShip, i, p.shape));
            }
        }

        private static (double avg, double min, double p95, double alloc) Time(Action body)
        {
            for (int w = 0; w < 3; w++) body();

            var samples = new double[Iters];
            var sw = new Stopwatch();
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < Iters; i++)
            {
                sw.Restart();
                body();
                sw.Stop();
                samples[i] = sw.Elapsed.TotalMilliseconds * 1000.0;
            }
            long a1 = GC.GetAllocatedBytesForCurrentThread();

            Array.Sort(samples);
            int p95i = Math.Clamp((int)Math.Ceiling(0.95 * Iters) - 1, 0, Iters - 1);
            double avg = 0;
            for (int i = 0; i < Iters; i++) avg += samples[i];
            return (avg / Iters, samples[0], samples[p95i], (a1 - a0) / (double)Iters);
        }

        private void RunCase(string name, List<SpacePart> a, List<SpacePart> b, DVector3 offB)
        {
            Extents(a, out var amin, out var amax);
            Extents(b, out var bmin, out var bmax);

            // ── 旧路径：每步重建 AABB + 接触收集 ──
            var boxesA = new List<CombatManager.PartAabb>(a.Count);
            var boxesB = new List<CombatManager.PartAabb>(b.Count);
            var filtersA = new List<CombatManager.PartAabb>(a.Count);
            var filtersB = new List<CombatManager.PartAabb>(b.Count);
            var legacyContacts = new List<CollisionContactPoint>(8);

            var rebuild = Time(() =>
            {
                BuildPartAabbs(a, DVector3.zero, boxesA);
                BuildPartAabbs(b, offB, boxesB);
            });
            var legacy = Time(() =>
            {
                CombatManager.CollectPartContacts(boxesA, boxesB,
                    DVector3.Max(amin, bmin + offB), DVector3.Min(amax, bmax + offB),
                    legacyContacts, 8, filtersA, filtersB);
            });

            // ── 盒路径：烘焙一次 + 缓存盒集 + 盒对盒 ──
            var gridA = VoxelShipSource.Build(a, out var offA);
            var gridB = VoxelShipSource.Build(b, out var offBv);
            var bake = Time(() => { VoxelShipSource.Build(a, out _); });

            var setA = VoxelBoxSet.Build(gridA);
            var setB = VoxelBoxSet.Build(gridB);
            var posA = DVector3.zero + offA;
            var posB = offB + offBv;
            var voxelContacts = new CollisionContactPoint[8];

            var voxel = Time(() =>
            {
                VoxelBoxCollision.Resolve(setA, posA, DQuaternion.identity,
                                          setB, posB, DQuaternion.identity, voxelContacts);
            });

            _out.WriteLine($"[台架·{name}] 零件 {a.Count}+{b.Count}｜盒 {setA.Count}+{setB.Count}｜B 偏移=({offB.x:F2},{offB.y:F2},{offB.z:F2})");
            _out.WriteLine($"[台架·{name}] 旧 part：AABB重建 {rebuild.avg:F1} µs（p95 {rebuild.p95:F1}，分配 {rebuild.alloc / 1024:F1} KB）" +
                           $"｜接触收集 {legacy.avg:F1} µs（p95 {legacy.p95:F1}，分配 {legacy.alloc / 1024:F1} KB，接触 {legacyContacts.Count}）" +
                           $"｜每步合计 {rebuild.avg + legacy.avg:F1} µs");
            _out.WriteLine($"[台架·{name}] 体素盒：烘焙 {bake.avg:F1} µs（p95 {bake.p95:F1}，分配 {bake.alloc / 1024:F1} KB，只在拓扑变化时付）" +
                           $"｜盒对盒 {voxel.avg:F2} µs（p95 {voxel.p95:F2}，分配 {voxel.alloc / 1024:F2} KB，接触 {CountSolid(voxelContacts)}）" +
                           $"｜每步合计 {voxel.avg:F2} µs");
            _out.WriteLine($"[台架·{name}] 每步比：旧/新 = {(legacy.avg + rebuild.avg) / Math.Max(0.001, voxel.avg):F2}×");
        }

        private static int CountSolid(CollisionContactPoint[] buf)
        {
            int n = 0;
            for (int i = 0; i < buf.Length; i++) if (buf[i].Normal.sqrMagnitude > 0.5) n++;
            return n;
        }

        [Fact]
        public void PartVsVoxel_SameGeometry()
        {
            // 全量重叠（B 只错开 0.5 m）：最坏情况，所有 part 对都进窄相
            RunCase("256件紧凑·全重叠", Compact256(), Compact256(), new DVector3(0.5, 0.5, 0.0));
            RunCase("B7长船·全重叠", LongShip(), LongShip(), new DVector3(0.5, 0.5, 0.5));
            // 单件大板：128×128×6，对照 handoff 的 1 盒对 1 盒
            RunCase("128×128×6板", new List<SpacePart> { BoxPart(1, 0, 0, 0, 128.0, 128.0, 6.0) },
                                  new List<SpacePart> { BoxPart(1, 0.5, 0, 0, 128.0, 128.0, 6.0) }, new DVector3(0.5, 0, 0));
        }
    }
}
