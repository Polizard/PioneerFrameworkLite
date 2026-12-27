using System.Globalization;
using System.Text;

namespace GalaxyOffline;

// 金标准：固定 seed "offline-test" 下的块星数、星属性与轨道位置，以 round-trip("R") 文本逐字比对。
// golden.txt 由 "--emit-golden" 生成并入库；测试读取时缺文件/缺键都算失败（不兜底）。
public static class Golden
{
    public const string FileName = "golden.txt";
    public sealed record GoldenCase(string Seed, long Target, BlockKey[] Blocks, (BlockKey Block, int Local)[] Stars);
    public static readonly GoldenCase[] Cases =
    {
        new("offline-test", 100_000_000L,
            new[] { new BlockKey(0, 0, 0), new BlockKey(16, 0, 0), new BlockKey(40, -30, 1), new BlockKey(-7, 12, -2) },
            new[] { (new BlockKey(0, 0, 0), 0), (new BlockKey(0, 0, 0), 7), (new BlockKey(16, 0, 0), 0), (new BlockKey(40, -30, 1), 0), (new BlockKey(-7, 12, -2), 0) }),
        new("offline-test", 1_000_000_000L,
            new[] { new BlockKey(0, 0, 0), new BlockKey(16, 0, 0), new BlockKey(40, -30, 1) },
            new[] { (new BlockKey(0, 0, 0), 0), (new BlockKey(16, 0, 0), 0), (new BlockKey(40, -30, 1), 0) }),
    };
    public static readonly double[] Times = { 0.0, 1000.0, 1_000_000.0 };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(double v) => v.ToString("R", Inv);
    private static string B(BlockKey k) => k.X.ToString(Inv) + "," + k.Y.ToString(Inv) + "," + k.Z.ToString(Inv);

    private static string P(BlockKey k, int local) => B(k) + "," + local.ToString(Inv);

    // 依次产出每条 "key = value"（确定性顺序）。
    public static void EnumerateValues(GalaxyGenerator gen, GoldenCase c, Action<string, string> emit)
    {
        string prefix = c.Seed + "|" + c.Target.ToString(Inv) + "|";
        foreach (BlockKey k in c.Blocks)
            emit(prefix + "count|" + B(k), gen.BlockStarCount(k).ToString(Inv));
        foreach ((BlockKey k, int local) in c.Stars)
        {
            StarIdentity ident = new(k, local);
            if (local >= gen.BlockStarCount(k)) throw new InvalidOperationException("golden star local index out of block range: " + P(k, local));
            StarRecord s = gen.GenerateStar(ident);
            string p = prefix + "star|" + P(k, local) + "|";
            emit(p + "id", s.Id.ToString(Inv));
            emit(p + "mass", F(s.MassSolar));
            emit(p + "spectral", s.Spectral);
            emit(p + "temperature", F(s.TemperatureK));
            emit(p + "planets", s.Planets.ToString(Inv));
            emit(p + "guidingRadius", F(s.GuidingRadiusLy));
            emit(p + "baseAngle", F(s.BaseAngleRad));
            emit(p + "radialAmp", F(s.RadialAmplitudeLy));
            emit(p + "radialPhase", F(s.RadialPhaseRad));
            emit(p + "z", F(s.ZLy));
            emit(p + "zAmp", F(s.ZAmplitudeLy));
            emit(p + "zPhase", F(s.ZPhaseRad));
            emit(p + "omega", F(s.OmegaRadPerYear));
            foreach (double t in Times)
            {
                StarPosition pos = gen.PositionAt(s, t);
                emit(prefix + "pos|" + P(k, local) + "|" + F(t), F(pos.X) + "," + F(pos.Y) + "," + F(pos.Z));
            }
        }
    }

    public static string Render()
    {
        StringBuilder sb = new();
        sb.AppendLine("# GalaxyOffline golden v1 (round-trip R-format doubles, invariant culture)");
        sb.AppendLine("# key = value; seeds: offline-test; regenerate: GalaxyOffline --emit-golden");
        HashSet<string> seen = new();
        foreach (GoldenCase c in Cases)
        {
            GalaxyGenerator gen = new(new GalaxyConfig(c.Seed, c.Target));
            EnumerateValues(gen, c, (key, value) =>
            {
                if (!seen.Add(key)) throw new InvalidOperationException("duplicate golden key: " + key);
                sb.Append(key).Append(" = ").AppendLine(value);
            });
        }
        return sb.ToString();
    }
}

public static class SelfTest
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static bool SamePosition(StarPosition a, StarPosition b) =>
        BitConverter.DoubleToInt64Bits(a.X) == BitConverter.DoubleToInt64Bits(b.X) &&
        BitConverter.DoubleToInt64Bits(a.Y) == BitConverter.DoubleToInt64Bits(b.Y) &&
        BitConverter.DoubleToInt64Bits(a.Z) == BitConverter.DoubleToInt64Bits(b.Z);

    public static int Run(string projectDir, Action<string> log)
    {
        int failures = 0;
        void Check(string name, bool ok, string detail)
        {
            log("[" + (ok ? "PASS" : "FAIL") + "] " + name + (detail.Length > 0 ? " — " + detail : ""));
            if (!ok) failures++;
        }

        // ---------- 1) 金标准逐字段比对 ----------
        string goldenPath = Path.Combine(projectDir, Golden.FileName);
        if (!File.Exists(goldenPath))
        {
            Check("golden file", false, "missing " + goldenPath + " (run --emit-golden)");
        }
        else
        {
            Dictionary<string, string> golden = new();
            bool parseOk = true;
            foreach (string raw in File.ReadAllLines(goldenPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                int eq = line.IndexOf(" = ", StringComparison.Ordinal);
                if (eq <= 0 || !golden.TryAdd(line[..eq], line[(eq + 3)..])) { parseOk = false; break; }
            }
            Check("golden parse", parseOk, golden.Count + " keys");
            if (parseOk)
            {
                HashSet<string> used = new();
                long compared = 0;
                List<string> mismatches = new();
                foreach (Golden.GoldenCase c in Golden.Cases)
                {
                    GalaxyGenerator gen = new(new GalaxyConfig(c.Seed, c.Target));
                    Golden.EnumerateValues(gen, c, (key, value) =>
                    {
                        compared++;
                        if (!golden.TryGetValue(key, out string? expected)) { mismatches.Add("missing " + key); return; }
                        used.Add(key);
                        if (!string.Equals(expected, value, StringComparison.Ordinal)) mismatches.Add(key + " expected=" + expected + " actual=" + value);
                    });
                }
                bool complete = mismatches.Count == 0 && used.Count == golden.Count;
                Check("golden bit-exact values", complete, compared + "/" + golden.Count + " keys compared" + (mismatches.Count > 0 ? "; first mismatch: " + mismatches[0] : "") + (used.Count != golden.Count ? "; unused golden keys=" + (golden.Count - used.Count) : ""));
            }
        }

        // ---------- 2) 确定性：同 seed 同 id 同 t；重复调用 / 新实例 / 逆序解析结果位级一致 ----------
        {
            GalaxyConfig c100 = new("offline-test", 100_000_000L);
            GalaxyGenerator a = new(c100), b = new(c100);
            StarIdentity[] ids =
            {
                new(new BlockKey(0, 0, 0), 0), new(new BlockKey(0, 0, 0), 7), new(new BlockKey(16, 0, 0), 0),
                new(new BlockKey(40, -30, 1), 0), new(new BlockKey(-7, 12, -2), 0),
            };
            double[] times = { 0.0, 1000.0, 1_000_000.0, 12.5 };
            bool repeatOk = true, freshOk = true, reverseOk = true;
            Dictionary<(ulong Id, double T), (StarRecord Star, StarPosition Pos)> forward = new();
            foreach (StarIdentity id in ids)
            {
                StarRecord s1 = a.GenerateStar(id);
                StarRecord s2 = a.GenerateStar(id);
                StarRecord s3 = b.GenerateStar(id);
                forward[(s1.Id, 0)] = (s1, default);
                foreach (double t in times)
                {
                    StarPosition p1 = a.PositionAt(s1, t), p2 = a.PositionAt(s2, t), p3 = b.PositionAt(s3, t);
                    forward[(s1.Id, t)] = (s1, p1);
                    repeatOk &= SamePosition(p1, p2) && s1.MassSolar == s2.MassSolar && s1.Planets == s2.Planets && s1.Spectral == s2.Spectral;
                    freshOk &= SamePosition(p1, p3) && BitConverter.DoubleToInt64Bits(s1.MassSolar) == BitConverter.DoubleToInt64Bits(s3.MassSolar) && s1.Id == s3.Id;
                }
            }
            // 逆序、在全新生成器实例上解析，逐项与正序结果位级比较（顺序无关）。
            GalaxyGenerator rev = new(c100);
            for (int i = ids.Length - 1; i >= 0; i--)
            {
                StarRecord s = rev.GenerateStar(ids[i]);
                foreach (double t in times)
                {
                    StarPosition p = rev.PositionAt(s, t);
                    var expected = forward[(s.Id, t)];
                    reverseOk &= BitConverter.DoubleToInt64Bits(expected.Star.MassSolar) == BitConverter.DoubleToInt64Bits(s.MassSolar)
                        && expected.Star.Spectral == s.Spectral && expected.Star.Planets == s.Planets && SamePosition(expected.Pos, p);
                }
            }
            Check("determinism repeat-call", repeatOk, ids.Length + " stars x " + times.Length + " epochs");
            Check("determinism fresh-instance", freshOk, "same seed/id/t");
            Check("determinism order-independent", reverseOk, "reverse order == forward order (bit-exact)");

            // 不同 seed 必须产生不同星：金标准首星质量作为参照。
            GalaxyGenerator other = new(new GalaxyConfig("offline-test-alt", 100_000_000L));
            StarRecord g0 = a.GenerateStar(ids[0]), o0 = other.GenerateStar(ids[0]);
            bool differs = BitConverter.DoubleToInt64Bits(g0.MassSolar) != BitConverter.DoubleToInt64Bits(o0.MassSolar)
                || !SamePosition(a.PositionAt(g0, 1000.0), other.PositionAt(o0, 1000.0));
            Check("seed sensitivity", differs, "offline-test vs offline-test-alt");

            // t=0 位置 == 块内基础位置 (r0, phi0, z0)
            bool baseOk = true;
            foreach (StarIdentity id in ids)
            {
                StarRecord s = a.GenerateStar(id);
                double r0 = s.GuidingRadiusLy + s.RadialAmplitudeLy * Math.Cos(s.RadialPhaseRad);
                double phi0 = s.BaseAngleRad + (s.RadialAmplitudeLy / Math.Max(s.GuidingRadiusLy, 1.0)) * (Math.Sin(s.RadialPhaseRad) - Math.Sin(s.RadialPhaseRad));
                double z0 = s.ZLy + s.ZAmplitudeLy * (Math.Sin(s.ZPhaseRad) - Math.Sin(s.ZPhaseRad));
                StarPosition p = a.PositionAt(s, 0.0);
                double err = Math.Sqrt(Math.Pow(p.X - r0 * Math.Cos(phi0), 2) + Math.Pow(p.Y - r0 * Math.Sin(phi0), 2) + Math.Pow(p.Z - z0, 2));
                baseOk &= err < 1e-9;
                // 基础位置必须落在块立方体内（空间索引 t=0 精确性的前提）
                double side = c100.BlockSideLy;
                baseOk &= Math.Abs(p.X - id.Block.X * side) <= side * 0.5 + 1e-9 && Math.Abs(p.Y - id.Block.Y * side) <= side * 0.5 + 1e-9 && Math.Abs(p.Z - id.Block.Z * side) <= side * 0.5 + 1e-9;
            }
            Check("t=0 position is in-block base position", baseOk, "err < 1e-9 ly & inside block cube");

            // 缓存顺序无关：两个 pager 以不同顺序取同一组块，逐星位级一致（完整密度）。
            BlockKey[] blocks = { new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(16, 0, 0), new(40, -30, 1), new(-7, 12, -2) };
            BlockPager pa = new(a, 4), pb = new(a, 4);
            foreach (BlockKey k in blocks) pa.GetBlock(k);
            for (int i = blocks.Length - 1; i >= 0; i--) pb.GetBlock(blocks[i]);
            bool cacheOrderOk = true;
            foreach (BlockKey k in blocks)
            {
                StarBlock ba = pa.GetBlock(k), bb = pb.GetBlock(k);
                cacheOrderOk &= ba.ExpectedCount == bb.ExpectedCount && ba.Stars.Length == bb.Stars.Length;
                for (int i = 0; i < Math.Min(ba.Stars.Length, bb.Stars.Length); i++)
                {
                    StarRecord x = ba.Stars[i], y = bb.Stars[i];
                    cacheOrderOk &= x.Id == y.Id && BitConverter.DoubleToInt64Bits(x.MassSolar) == BitConverter.DoubleToInt64Bits(y.MassSolar)
                        && x.Spectral == y.Spectral && x.Planets == y.Planets && BitConverter.DoubleToInt64Bits(x.GuidingRadiusLy) == BitConverter.DoubleToInt64Bits(y.GuidingRadiusLy)
                        && BitConverter.DoubleToInt64Bits(x.BaseAngleRad) == BitConverter.DoubleToInt64Bits(y.BaseAngleRad);
                }
            }
            Check("pager LRU order-independent", cacheOrderOk && pa.Count == 4 && pb.Count == 4, "different request orders -> identical blocks");
        }

        // ---------- 3) 小范围暴力对照（范围查询 + 最近星，t=0 与 t!=0） ----------
        {
            GalaxyConfig cfg = new("verify-small", 300_000L);
            GalaxyGenerator gen = new(cfg);
            BlockStarIndex index = new(gen);
            double side = cfg.BlockSideLy;
            StarPosition[] centers =
            {
                new(0, 0, 0), new(2500, 1800, 300), new(7000, -2000, 100), new(30000, 5000, 0), new(-12000, 9000, -400),
            };
            (double R, double T)[] rangeSpecs = { (1600, 0), (2500, 0), (1200, 1000), (2200, 2500), (3000, 0), (1200, 1_000_000) };
            int rangeCases = 0, rangeMismatch = 0; long rangeStarsChecked = 0, rangeHits = 0;
            foreach (StarPosition center in centers)
            {
                foreach ((double R, double T) in rangeSpecs)
                {
                    // 中心点放大到该区间内的不同位置，避免只测原点
                    StarPosition c = center;
                    RangeResult got = SpatialQueries.QueryRange(gen, index, c, R, T);
                    List<StarHit> brute = BruteRange(gen, c, R, T);
                    rangeCases++;
                    bool ok = got.Hits.Count == brute.Count;
                    if (ok)
                    {
                        for (int i = 0; i < brute.Count; i++)
                            ok &= got.Hits[i].Id == brute[i].Id && got.Hits[i].DistanceLy == brute[i].DistanceLy && SamePosition(got.Hits[i].Position, brute[i].Position);
                    }
                    if (!ok) rangeMismatch++;
                    rangeHits += got.Hits.Count;
                    rangeStarsChecked += got.Stats.StarsScanned;
                    // 查询不扫描全银河：生成的块数远小于总块数，且没有全量实体化
                    if (got.Stats.BlocksGenerated > 4000) rangeMismatch++;
                }
            }
            Check("range query == brute force", rangeMismatch == 0, rangeCases + " cases (" + (rangeSpecs.Length * centers.Length) + "), hits=" + rangeHits + ", pruned-scan stars=" + rangeStarsChecked);

            // 最近星暴力对照：扫描以点所在块为中心的 (2W+1)^3 邻域，校验包围盒边界足够远（扣掉位移上界仍大于暴力最优），从而暴力最优即全局最优。
            (StarPosition P, double T)[] nearestSpecs = { (new(0, 0, 0), 0), (new(2500, 1800, 300), 0), (new(7000, -2000, 100), 0), (new(30000, 5000, 0), 0), (new(-12000, 9000, -400), 0), (new(2500, 1800, 300), 1000), (new(7000, -2000, 100), 1000) };
            int nearestCases = 0, nearestMismatch = 0; long nearestStarsChecked = 0;
            foreach ((StarPosition p, double T) in nearestSpecs)
            {
                NearestResult got = SpatialQueries.Nearest(gen, index, p, 2000.0, T);
                bool ok = got.Found && got.Star != null;
                StarHit? bruteBest = null;
                bool certified = false;
                for (int W = 3; W <= 16 && !certified; W++)
                {
                    StarHit? localBest = BruteNearest(gen, index, p, T, W, out long scanned);
                    if (localBest == null) continue;
                    // 包围盒边界到 p 的最短距离（保守，扣全局位移上界）
                    double margin = BoxMargin(p, BlockGeometry.BlockContaining(p.X, p.Y, p.Z, side), W, side) - (T == 0.0 ? 0.0 : BlockGeometry.GlobalDisplacementBoundAt(T, cfg.DiskRadiusLy));
                    if (margin > localBest.DistanceLy)
                    {
                        certified = true;
                        bruteBest = localBest;
                        nearestStarsChecked += scanned;
                    }
                }
                if (!certified || bruteBest == null) ok = false;
                else ok &= got.Star!.Id == bruteBest.Id && got.Star.DistanceLy == bruteBest.DistanceLy && SamePosition(got.Star.Position, bruteBest.Position)
                    && got.Star.Block == bruteBest.Block && got.Star.LocalIndex == bruteBest.LocalIndex;
                ok &= got.Stats.BlocksGenerated <= 4096;
                if (!ok) nearestMismatch++;
                nearestCases++;
            }
            Check("nearest query == brute force", nearestMismatch == 0, nearestCases + " cases (t=0 & t=1000), brute-scanned stars=" + nearestStarsChecked);

            // 空结果路径：块中心、极小半径 → 精确返回 Found=false
            StarPosition emptyCenter = new(2500.0, 1800.0, 300.0);
            NearestResult none = SpatialQueries.Nearest(gen, index, emptyCenter, 1e-9, 0.0);
            Check("nearest empty within tiny radius", !none.Found && none.Star == null && none.Stats.StarsScanned == gen.BlockStarCount(new BlockKey(5, 4, 1)), "starsScanned=" + none.Stats.StarsScanned);

            // 查询顺序无关：新实例/新索引重复，结果位级一致
            GalaxyGenerator gen2 = new(cfg); BlockStarIndex index2 = new(gen2);
            bool queryRepeat = true;
            foreach (StarPosition center in centers)
            {
                RangeResult r1 = SpatialQueries.QueryRange(gen, index, center, 2200, 0);
                RangeResult r2 = SpatialQueries.QueryRange(gen2, index2, center, 2200, 0);
                queryRepeat &= r1.Hits.Count == r2.Hits.Count;
                for (int i = 0; i < Math.Min(r1.Hits.Count, r2.Hits.Count); i++) queryRepeat &= r1.Hits[i].Id == r2.Hits[i].Id && SamePosition(r1.Hits[i].Position, r2.Hits[i].Position);
                NearestResult n1 = SpatialQueries.Nearest(gen, index, center, 2000, 0);
                NearestResult n2 = SpatialQueries.Nearest(gen2, index2, center, 2000, 0);
                queryRepeat &= n1.Found == n2.Found && n1.Star?.Id == n2.Star?.Id && n1.Star?.DistanceLy == n2.Star?.DistanceLy;
            }
            Check("queries deterministic/order-independent", queryRepeat, "fresh index repeat");

            // 参数校验必须抛异常（不兜底）
            bool threw = false;
            try { SpatialQueries.QueryRange(gen, index, new StarPosition(double.NaN, 0, 0), 10); } catch (ArgumentException) { threw = true; }
            bool threw2 = false;
            try { SpatialQueries.Nearest(gen, index, new StarPosition(0, 0, 0), double.PositiveInfinity); } catch (ArgumentOutOfRangeException) { threw2 = true; }
            bool threw3 = false;
            try { SpatialQueries.QueryRange(gen, index, new StarPosition(0, 0, 0), -1); } catch (ArgumentOutOfRangeException) { threw3 = true; }
            Check("query argument validation throws", threw && threw2 && threw3, "NaN center / infinite maxRadius / negative radius");
        }

        log(failures == 0 ? "ALL SELF-TESTS PASSED" : "SELF-TESTS FAILED: " + failures);
        return failures;
    }

    // 暴力范围：不做 AABB 剪枝，只按球的外接块范围全扫、逐星过滤。
    private static List<StarHit> BruteRange(GalaxyGenerator gen, StarPosition center, double radius, double years)
    {
        double side = gen.Config.BlockSideLy;
        double reach = radius + (years == 0.0 ? 0.0 : BlockGeometry.GlobalDisplacementBoundAt(years, gen.Config.DiskRadiusLy));
        int x0 = (int)Math.Floor((center.X - reach) / side - 0.5), x1 = (int)Math.Ceiling((center.X + reach) / side + 0.5);
        int y0 = (int)Math.Floor((center.Y - reach) / side - 0.5), y1 = (int)Math.Ceiling((center.Y + reach) / side + 0.5);
        int z0 = (int)Math.Floor((center.Z - reach) / side - 0.5), z1 = (int)Math.Ceiling((center.Z + reach) / side + 0.5);
        double r2 = radius * radius;
        List<StarHit> hits = new();
        for (int bx = x0; bx <= x1; bx++)
            for (int by = y0; by <= y1; by++)
                for (int bz = z0; bz <= z1; bz++)
                {
                    BlockKey key = new(bx, by, bz);
                    int n = gen.BlockStarCount(key);
                    for (int i = 0; i < n; i++)
                    {
                        StarRecord star = gen.GenerateStar(new StarIdentity(key, i));
                        StarPosition pos = gen.PositionAt(star, years);
                        double dx = pos.X - center.X, dy = pos.Y - center.Y, dz = pos.Z - center.Z;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 <= r2) hits.Add(new StarHit(star.Id, key, i, Math.Sqrt(d2), star, pos));
                    }
                }
        hits.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        return hits;
    }

    private static StarHit? BruteNearest(GalaxyGenerator gen, BlockStarIndex index, StarPosition point, double years, int W, out long scanned)
    {
        double side = gen.Config.BlockSideLy;
        BlockKey c = BlockGeometry.BlockContaining(point.X, point.Y, point.Z, side);
        StarHit? best = null;
        double bestDist = double.PositiveInfinity;
        scanned = 0;
        for (int bx = c.X - W; bx <= c.X + W; bx++)
            for (int by = c.Y - W; by <= c.Y + W; by++)
                for (int bz = c.Z - W; bz <= c.Z + W; bz++)
                {
                    BlockKey key = new(bx, by, bz);
                    int n = index.Count(key);
                    for (int i = 0; i < n; i++)
                    {
                        StarRecord star = gen.GenerateStar(new StarIdentity(key, i));
                        StarPosition pos = gen.PositionAt(star, years);
                        double dx = pos.X - point.X, dy = pos.Y - point.Y, dz = pos.Z - point.Z;
                        double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        scanned++;
                        if (dist < bestDist || (dist == bestDist && best != null && star.Id < best.Id))
                        {
                            bestDist = dist;
                            best = new StarHit(star.Id, key, i, dist, star, pos);
                        }
                    }
                }
        return best;
    }

    // 以 c 为中心、W 层块的外接立方体表面到 p 的最短距离。
    private static double BoxMargin(StarPosition p, BlockKey c, int W, double side)
    {
        double loX = (c.X - W - 0.5) * side, hiX = (c.X + W + 0.5) * side;
        double loY = (c.Y - W - 0.5) * side, hiY = (c.Y + W + 0.5) * side;
        double loZ = (c.Z - W - 0.5) * side, hiZ = (c.Z + W + 0.5) * side;
        return Math.Min(Math.Min(p.X - loX, hiX - p.X), Math.Min(Math.Min(p.Y - loY, hiY - p.Y), Math.Min(p.Z - loZ, hiZ - p.Z)));
    }
}
