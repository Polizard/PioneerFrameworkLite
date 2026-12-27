using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace GalaxyOffline;

public static class Program
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Main(string[] args)
    {
        string projectDir = FindProjectDir();
        if (args.Contains("--emit-golden"))
        {
            string goldenPath = Path.Combine(projectDir, Golden.FileName);
            File.WriteAllText(goldenPath, Golden.Render(), new UTF8Encoding(false));
            Console.WriteLine("wrote " + goldenPath);
            return 0;
        }
        Tee tee = new();
        int failures;
        try
        {
            tee.Line("GalaxyOffline lazy-galaxy offline prototype (pure C#, deterministic; no game/PFL backend code touched)");
            tee.Line("Runtime: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription + ", GC server=" + System.Runtime.GCSettings.IsServerGC + ", CPU=" + Environment.ProcessorCount + " logical cores");
            tee.Line("");
            tee.Line("=== Self-tests ===");
            failures = SelfTest.Run(projectDir, tee.Line);
            foreach (long target in new[] { 100_000_000L, 1_000_000_000L }) RunBench(tee, projectDir, target);
            tee.Line("");
            tee.Line(failures == 0 ? "VERDICT: PASS (all self-tests passed)" : "VERDICT: FAIL (" + failures + " self-test failure(s))");
        }
        finally
        {
            File.WriteAllText(Path.Combine(projectDir, "benchmark_result.txt"), tee.Text, new UTF8Encoding(false));
        }
        return failures == 0 ? 0 : 1;
    }

    private sealed class Tee
    {
        private readonly StringBuilder _sb = new();
        public void Line(string text) { Console.WriteLine(text); _sb.Append(text).Append('\n'); }
        public string Text => _sb.ToString();
    }

    private static string FindProjectDir()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            DirectoryInfo? d = new DirectoryInfo(start);
            while (d != null)
            {
                if (File.Exists(Path.Combine(d.FullName, "GalaxyOffline.csproj"))) return d.FullName;
                d = d.Parent;
            }
        }
        throw new DirectoryNotFoundException("GalaxyOffline.csproj not found from AppContext.BaseDirectory or current directory");
    }

    private static double Ms(Stopwatch sw) => sw.Elapsed.TotalMilliseconds;

    private static double Distance(StarPosition a, StarPosition b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    // 32 块流式窗口：与旧基准同一组块（11 块 z=0 轴 + 21 块 z=1 邻域）。
    private static BlockKey[] StreamBlocks(int multiplier)
    {
        List<BlockKey> blocks = new();
        for (int bx = -5; bx <= 5; bx++) blocks.Add(new BlockKey(bx * multiplier, 0, 0));
        int taken = 0;
        for (int by = -1; by <= 1 && taken < 21; by++)
            for (int bx = -4; bx <= 4 && taken < 21; bx++, taken++)
                blocks.Add(new BlockKey(bx * multiplier, by * multiplier, multiplier));
        if (blocks.Count != 32) throw new InvalidOperationException("stream window must contain 32 blocks");
        return blocks.ToArray();
    }

    private static (double ms, long materialized, long full, double memMB, int resident, ulong firstId, double firstMass) MeasureStream(GalaxyGenerator gen, BlockKey[] blocks, int capacity)
    {
        BlockPager pager = new(gen, capacity);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long memBefore = GC.GetTotalMemory(true);
        Stopwatch sw = Stopwatch.StartNew();
        long materialized = 0, full = 0;
        ulong firstId = 0; double firstMass = 0;
        bool first = true;
        foreach (BlockKey k in blocks)
        {
            StarBlock b = pager.GetBlock(k);
            materialized += b.Stars.Length;
            full += b.ExpectedCount;
            if (first && b.Stars.Length > 0) { firstId = b.Stars[0].Id; firstMass = b.Stars[0].MassSolar; first = false; }
        }
        sw.Stop();
        long memAfter = GC.GetTotalMemory(true);
        // 让 pager 保持存活到测量之后
        GC.KeepAlive(pager);
        return (Ms(sw), materialized, full, (memAfter - memBefore) / (1024.0 * 1024.0), pager.Count, firstId, firstMass);
    }

    private static void RunBench(Tee tee, string projectDir, long target)
    {
        tee.Line("");
        tee.Line("=== TargetStars=" + target.ToString("N0", Inv) + " ===");
        Stopwatch sw = Stopwatch.StartNew();
        GalaxyConfig cfg = new("offline-test", target);
        GalaxyGenerator gen = new(cfg);
        sw.Stop();
        tee.Line("init: " + Ms(sw).ToString("F2", Inv) + " ms; normalization=" + gen.DensityNormalization.ToString("E3", Inv));
        tee.Line("central block lambda=" + gen.BlockExpectedStars(new BlockKey(0, 0, 0)).ToString("F1", Inv) + "; blockSide=" + cfg.BlockSideLy.ToString(Inv) + " ly");

        // 1) 基本确定性 + 轨道解析检查
        BlockKey bk = new(0, 0, 0);
        StarIdentity sid = new(bk, 0);
        ulong starId = sid.Pack();
        StarRecord s1 = gen.GenerateStar(sid); StarRecord s2 = gen.GenerateStar(sid);
        StarPosition p0 = gen.PositionAt(s1, 0.0); StarPosition p0b = gen.PositionAt(s2, 0.0);
        StarPosition p1 = gen.PositionAt(s1, 1000.0); StarPosition p2 = gen.PositionAt(s1, 1_000_000.0);
        bool det = s1.MassSolar == s2.MassSolar && s1.Spectral == s2.Spectral && BitConverter.DoubleToInt64Bits(p0.X) == BitConverter.DoubleToInt64Bits(p0b.X) && BitConverter.DoubleToInt64Bits(p0.Y) == BitConverter.DoubleToInt64Bits(p0b.Y) && BitConverter.DoubleToInt64Bits(p0.Z) == BitConverter.DoubleToInt64Bits(p0b.Z);
        bool finite = double.IsFinite(p0.X) && double.IsFinite(p1.X) && double.IsFinite(p2.X);
        double moved = Distance(p1, p0);
        double movedLong = Distance(p2, p0);
        tee.Line("determinism=" + det + " finite=" + finite + " mass=" + s1.MassSolar.ToString("F3", Inv) + " class=" + s1.Spectral + " planets=" + s1.Planets
            + " moved@1ky=" + moved.ToString("F2", Inv) + "ly moved@1My=" + movedLong.ToString("F1", Inv) + "ly");
        bool packOk = StarIdentity.TryUnpack(starId, out StarIdentity un) && un.Block == bk && un.LocalIndex == 0;
        tee.Line("pack/unpack=" + packOk + " id=" + starId);

        // 2) 单星直接解析（随机 ID；不构造整盘对象）
        const int directN = 100_000;
        sw.Restart();
        int okCount = 0;
        double checksum = 0.0;
        for (int i = 0; i < directN; i++)
        {
            Rng64 qr = new Rng64((ulong)i * 0x9E3779B97F4A7C15UL + 12345);
            int bx = (int)(qr.NextDouble() * 101) - 50;
            int by = (int)(qr.NextDouble() * 101) - 50;
            int bz = (int)(qr.NextDouble() * 9) - 4;
            BlockKey key = new BlockKey(bx, by, bz);
            int n = gen.BlockStarCount(key);
            if (n <= 0) continue;
            int local = qr.NextInt(n);
            ulong id = new StarIdentity(key, local).Pack();
            if (gen.TryResolveStar(id, out StarRecord st)) { okCount++; checksum += st.MassSolar; }
        }
        sw.Stop();
        tee.Line("direct resolve: " + okCount + "/" + directN + " ok in " + Ms(sw).ToString("F1", Inv) + " ms (" + (okCount / Math.Max(sw.Elapsed.TotalSeconds, 1e-9)).ToString("F0", Inv) + "/s), checksum=" + checksum.ToString("F1", Inv));

        // 3) 空间查询基准（块索引 + 邻域块；t=0）
        BlockStarIndex index = new(gen);
        (StarPosition P, string Name)[] points =
        {
            (new StarPosition(0, 0, 0), "origin"),
            (new StarPosition(8000, 0, 0), "r=8kly"),
            (new StarPosition(20000, 5000, 0), "r=20.6kly"),
        };
        foreach ((StarPosition pt, string name) in points)
        {
            sw.Restart();
            NearestResult nr = SpatialQueries.Nearest(gen, index, pt, 2000.0, 0.0);
            sw.Stop();
            string dist = nr.Found && nr.Star != null ? nr.Star.DistanceLy.ToString("F3", Inv) + " ly" : "none";
            tee.Line("nearest[" + name + "]: " + Ms(sw).ToString("F2", Inv) + " ms; found=" + nr.Found + " dist=" + dist
                + "; blocksProbed=" + nr.Stats.BlocksProbed + " blocksGenerated=" + nr.Stats.BlocksGenerated + " starsScanned=" + nr.Stats.StarsScanned);
        }
        foreach ((StarPosition pt, string name) in points)
        {
            sw.Restart();
            RangeResult rr = SpatialQueries.QueryRange(gen, index, pt, 500.0, 0.0);
            sw.Stop();
            tee.Line("range[" + name + ", R=500ly]: " + Ms(sw).ToString("F1", Inv) + " ms; hits=" + rr.Hits.Count
                + "; blocksGenerated=" + rr.Stats.BlocksGenerated + " starsScanned=" + rr.Stats.StarsScanned);
        }
        {
            StarPosition pt = points[0].Item1;
            sw.Restart();
            NearestResult nrT = SpatialQueries.Nearest(gen, index, pt, 2000.0, 1000.0);
            sw.Stop();
            tee.Line("nearest[origin, t=1000yr]: " + Ms(sw).ToString("F2", Inv) + " ms; found=" + nrT.Found
                + "; blocksProbed=" + nrT.Stats.BlocksProbed + " blocksGenerated=" + nrT.Stats.BlocksGenerated + " starsScanned=" + nrT.Stats.StarsScanned);
            sw.Restart();
            RangeResult rrT = SpatialQueries.QueryRange(gen, index, pt, 500.0, 1000.0);
            sw.Stop();
            tee.Line("range[origin, R=500ly, t=1000yr]: " + Ms(sw).ToString("F1", Inv) + " ms; hits=" + rrT.Hits.Count
                + "; blocksGenerated=" + rrT.Stats.BlocksGenerated + " starsScanned=" + rrT.Stats.StarsScanned);
        }

        // 4) 块流式生成：默认配置（全量实体化，LRU 容量 32）
        BlockKey[] baseBlocks = StreamBlocks(1);
        var baseStream = MeasureStream(gen, baseBlocks, 32);
        double baseRate = baseStream.materialized / Math.Max(baseStream.ms / 1000.0, 1e-9);
        tee.Line("block streaming[default side=500 cap=unlimited]: residentBlocks=" + baseStream.resident + "/32 generatedStars=" + baseStream.materialized
            + " (full=" + baseStream.full + ") in " + baseStream.ms.ToString("F1", Inv) + " ms (" + baseRate.ToString("F0", Inv) + " stars/s), cacheMem=" + baseStream.memMB.ToString("F2", Inv) + " MB");

        // 5) 缓存逐出压力：容量 32，随机再取 200 块
        {
            BlockPager pager = new(gen, 32);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memEmpty = GC.GetTotalMemory(true); // 空 pager 基线：之后减去它 = 逐出压力结束后仍常驻的缓存内存
            foreach (BlockKey k in baseBlocks) pager.GetBlock(k);
            sw.Restart();
            ulong generatedBefore = (ulong)pager.GeneratedStars;
            Rng64 qr2 = new Rng64(777);
            for (int i = 0; i < 200; i++)
            {
                int bx = (int)(qr2.NextDouble() * 81) - 40, by = (int)(qr2.NextDouble() * 81) - 40, bz = (int)(qr2.NextDouble() * 9) - 4;
                pager.GetBlock(new BlockKey(bx, by, bz));
            }
            sw.Stop();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memAfter = GC.GetTotalMemory(true);
            tee.Line("eviction stress: 200 random blocks in " + Ms(sw).ToString("F1", Inv) + " ms; cacheCount=" + pager.Count + "/32; materializedDelta=" + (pager.GeneratedStars - (long)generatedBefore)
                + "; retainedCacheMem=" + ((memAfter - memEmpty) / (1024.0 * 1024.0)).ToString("F2", Inv) + " MB");
            GC.KeepAlive(pager);
        }

        // 6) 内存可控性：降低块实体化数量（cap LOD）或缩小块边长（每块星数随体积下降）
        tee.Line("memory-control variants (same seed/target, same 32-block physical window, LRU capacity 32):");
        (int mult, int cap, string label)[] variants =
        {
            (1, 0, "side=500ly cap=unlimited (baseline)"),
            (1, 256, "side=500ly cap=256/block"),
            (1, 64, "side=500ly cap=64/block"),
            (4, 0, "side=125ly cap=unlimited"),
            (4, 64, "side=125ly cap=64/block"),
        };
        foreach ((int mult, int cap, string label) in variants)
        {
            GalaxyGenerator vgen = mult == 1 && cap == 0 ? gen : new GalaxyGenerator(new GalaxyConfig("offline-test", target, BlockSideLy: 500.0 / mult, MaterializeCapPerBlock: cap));
            var st = MeasureStream(vgen, StreamBlocks(mult), 32);
            double bytesPerStar = st.materialized > 0 ? st.memMB * 1024.0 * 1024.0 / st.materialized : 0.0;
            double rate = st.materialized / Math.Max(st.ms / 1000.0, 1e-9);
            tee.Line("  [" + label + "] materialized=" + st.materialized + " full=" + st.full + " in " + st.ms.ToString("F1", Inv) + " ms (" + rate.ToString("F0", Inv)
                + " stars/s); cacheMem=" + st.memMB.ToString("F2", Inv) + " MB; bytes/materializedStar=" + bytesPerStar.ToString("F1", Inv));
        }
        // LOD 不影响单星直接解析（cap=256 时块只存 256 星，但 local 1000 仍直接解析且与全量一致）
        {
            GalaxyGenerator capped = new GalaxyGenerator(new GalaxyConfig("offline-test", target, MaterializeCapPerBlock: 256));
            StarBlock cb = capped.GenerateBlock(new BlockKey(0, 0, 0));
            int fullCount0 = gen.BlockStarCount(new BlockKey(0, 0, 0));
            int local = Math.Min(1000, fullCount0 - 1);
            bool okA = gen.TryResolveStar(new StarIdentity(new BlockKey(0, 0, 0), local).Pack(), out StarRecord fullStar);
            bool okB = capped.TryResolveStar(new StarIdentity(new BlockKey(0, 0, 0), local).Pack(), out StarRecord capStar);
            bool same = okA && okB && fullStar.MassSolar == capStar.MassSolar && fullStar.Spectral == capStar.Spectral && fullStar.Planets == capStar.Planets
                && BitConverter.DoubleToInt64Bits(fullStar.GuidingRadiusLy) == BitConverter.DoubleToInt64Bits(capStar.GuidingRadiusLy)
                && BitConverter.DoubleToInt64Bits(gen.PositionAt(fullStar, 1000).X) == BitConverter.DoubleToInt64Bits(capped.PositionAt(capStar, 1000).X);
            tee.Line("  LOD cap=256: materializedInBlock=" + cb.Stars.Length + "/" + cb.ExpectedCount + "; directResolve(local=" + local + ") equals full=" + same);
        }

        // 7) 星图预览导出（PPM，240x240；确定性 = 重复导出 SHA-256 一致）
        {
            string outDir = Path.Combine(projectDir, "out");
            string previewPath = Path.Combine(outDir, "galaxy_preview_" + target.ToString(Inv) + ".ppm");
            double halfExtent = cfg.DiskRadiusLy * 1.15;
            sw.Restart();
            PreviewStats pv1 = PreviewExporter.ExportPpm(gen, previewPath, 240, 240, 4, halfExtent, 2250.0);
            sw.Stop();
            PreviewStats pv2 = PreviewExporter.ExportPpm(gen, previewPath, 240, 240, 4, halfExtent, 2250.0);
            bool headerOk = File.Exists(previewPath) && File.ReadAllBytes(previewPath).AsSpan(0, 15).SequenceEqual(System.Text.Encoding.ASCII.GetBytes("P6\n240 240\n255\n"));
            bool fileOk = headerOk && new FileInfo(previewPath).Length == 15 + 240 * 240 * 3;
            tee.Line("preview PPM: 240x240, " + pv1.StarsSampled + " samples from " + pv1.BlocksWithStars + "/" + pv1.BlocksScanned + " blocks in " + Ms(sw).ToString("F0", Inv)
                + " ms (x2 exports); bytes=" + new FileInfo(previewPath).Length + "; header/format=" + fileOk
                + "; sha256=" + pv1.Sha256Hex.Substring(0, 16) + "...; repeatEqual=" + (pv1.Sha256Hex == pv2.Sha256Hex) + "; path=out/galaxy_preview_" + target.ToString(Inv) + ".ppm");
            if (target == 100_000_000L)
            {
                GalaxyGenerator alt = new GalaxyGenerator(new GalaxyConfig("offline-test-alt", target));
                string altPath = Path.Combine(outDir, "_seed_alt_preview.ppm");
                PreviewStats pva = PreviewExporter.ExportPpm(alt, altPath, 240, 240, 4, halfExtent, 2250.0);
                File.Delete(altPath);
                tee.Line("preview seed sensitivity: sha256(offline-test) != sha256(offline-test-alt) = " + (pv1.Sha256Hex != pva.Sha256Hex));
            }
        }
    }
}
